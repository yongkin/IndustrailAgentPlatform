"""文件夹切片入库与向量检索。"""

from __future__ import annotations

import hashlib
import time
from pathlib import Path
from typing import Any, Literal

from pymilvus import DataType, MilvusClient

from .chunker import DEFAULT_EXTENSIONS, TextChunk, chunk_file, iter_source_files
from .config import Settings
from .embedding import Embedder, build_embedder
from .milvus_service import MilvusService

IngestMode = Literal["skip", "replace"]


class IngestService:
    """扫描文件夹 -> 切片 -> 向量化 -> 写入 Milvus，并提供检索。"""

    def __init__(
        self,
        settings: Settings,
        milvus: MilvusService,
        embedder: Embedder | None = None,
    ) -> None:
        self._settings = settings
        self._milvus = milvus
        self._embedder = embedder

    @property
    def embedder(self) -> Embedder:
        # 模型加载/下载耗时，惰性初始化避免拖慢服务启动
        if self._embedder is None:
            self._embedder = build_embedder(self._settings)
        return self._embedder

    def resolve_root(self, path: str) -> Path:
        """校验路径位于 INGEST_ROOT 白名单内且是已存在的目录。"""
        allowed_root = Path(self._settings.ingest_root).resolve()
        target = Path(path).resolve()
        if not target.is_relative_to(allowed_root):
            raise PermissionError(f"路径必须在 {allowed_root} 之下")
        if not target.is_dir():
            raise FileNotFoundError(f"目录不存在: {target}")
        return target

    def ingest_path(
        self,
        path: str,
        *,
        collection: str | None = None,
        chunk_size: int = 800,
        overlap: int = 100,
        recursive: bool = True,
        mode: IngestMode = "skip",
    ) -> dict[str, Any]:
        """执行文件夹入库，单文件失败不中断整体任务。"""
        if chunk_size < 100 or chunk_size > 8000:
            raise ValueError("chunk_size 必须在 100 ~ 8000 之间")
        if overlap < 0 or overlap >= chunk_size:
            raise ValueError("overlap 必须满足 0 <= overlap < chunk_size")
        if mode not in ("skip", "replace"):
            raise ValueError(f"不支持的入库模式: {mode}")

        collection = collection or self._settings.ingest_collection
        root = self.resolve_root(path)
        files = iter_source_files(
            root,
            recursive=recursive,
            extensions=self._extensions(),
            max_file_mb=self._settings.ingest_max_file_mb,
            max_files=self._settings.ingest_max_files,
        )

        start = time.perf_counter()
        stats: dict[str, Any] = {
            "ok": True,
            "collection": collection,
            "root": str(root),
            "embedding": self.embedder.name,
            "parser": self._settings.ingest_parser,
            "files_scanned": len(files),
            "files_indexed": 0,
            "files_skipped": 0,
            "files_failed": 0,
            "chunks_inserted": 0,
            "duration_ms": 0.0,
            "errors": [],
        }
        if not files:
            stats["duration_ms"] = round((time.perf_counter() - start) * 1000, 2)
            return stats

        self.ensure_collection(collection, self.embedder.dimension)

        for source in files:
            try:
                file_hash = _sha256_file(source.path)
                if mode == "skip" and self._source_exists(collection, source.relative):
                    stats["files_skipped"] += 1
                    continue

                chunks = chunk_file(
                    source,
                    chunk_size=chunk_size,
                    overlap=overlap,
                    parser=self._settings.ingest_parser,
                )
                if not chunks:
                    stats["files_skipped"] += 1
                    continue

                if mode == "replace":
                    self._delete_by_source(collection, source.relative)
                self._insert_chunks(collection, chunks, file_hash)

                stats["files_indexed"] += 1
                stats["chunks_inserted"] += len(chunks)
            except Exception as exc:  # noqa: BLE001 - 单文件失败不影响整体
                stats["files_failed"] += 1
                stats["errors"].append({"file": source.relative, "error": str(exc)})

        stats["duration_ms"] = round((time.perf_counter() - start) * 1000, 2)
        stats["ok"] = stats["files_failed"] == 0
        return stats

    def search(
        self,
        query: str,
        *,
        collection: str | None = None,
        top_k: int = 5,
    ) -> dict[str, Any]:
        """用同一 Embedder 编码查询并执行向量检索。"""
        if not query.strip():
            raise ValueError("query 不能为空")
        if not 1 <= top_k <= 50:
            raise ValueError("top_k 必须在 1 ~ 50 之间")

        collection = collection or self._settings.ingest_collection
        client = self._milvus.client
        if not client.has_collection(collection_name=collection):
            raise FileNotFoundError(f"集合不存在: {collection}，请先执行入库")

        hits = client.search(
            collection_name=collection,
            data=[self.embedder.embed([query])[0]],
            limit=top_k,
            output_fields=["text", "source", "chunk_index"],
            consistency_level="Strong",
        )
        results = []
        for hit in hits[0]:
            entity = hit.get("entity", {})
            results.append(
                {
                    "score": hit.get("distance"),
                    "text": entity.get("text"),
                    "source": entity.get("source"),
                    "chunk_index": entity.get("chunk_index"),
                }
            )
        return {
            "ok": True,
            "query": query,
            "collection": collection,
            "embedding": self.embedder.name,
            "count": len(results),
            "hits": results,
        }

    def ensure_collection(self, name: str, dimension: int) -> None:
        """集合不存在则按固定 schema 创建并加载；已存在则校验维度。"""
        client = self._milvus.client
        if client.has_collection(collection_name=name):
            described = client.describe_collection(collection_name=name)
            fields = described.get("fields", []) if isinstance(described, dict) else []
            for field in fields:
                if field.get("name") != "embedding":
                    continue
                existing = int((field.get("params") or {}).get("dim", 0) or 0)
                if existing and existing != dimension:
                    raise ValueError(
                        f"集合 {name} 的向量维度为 {existing}，"
                        f"与当前 Embedder 维度 {dimension} 不一致，请更换集合名"
                    )
        else:
            schema = MilvusClient.create_schema(auto_id=True, enable_dynamic_field=True)
            schema.add_field("id", DataType.INT64, is_primary=True)
            schema.add_field("embedding", DataType.FLOAT_VECTOR, dim=dimension)
            schema.add_field("text", DataType.VARCHAR, max_length=65535)
            schema.add_field("source", DataType.VARCHAR, max_length=1024)
            schema.add_field("file_hash", DataType.VARCHAR, max_length=64)
            schema.add_field("chunk_hash", DataType.VARCHAR, max_length=64)
            schema.add_field("chunk_index", DataType.INT64)
            schema.add_field("indexed_at", DataType.INT64)

            index_params = client.prepare_index_params()
            index_params.add_index(
                field_name="embedding",
                index_type="AUTOINDEX",
                metric_type="COSINE",
            )
            client.create_collection(
                collection_name=name,
                schema=schema,
                index_params=index_params,
            )
        client.load_collection(collection_name=name)

    def _extensions(self) -> frozenset[str]:
        raw = self._settings.ingest_extensions.strip()
        if not raw:
            return DEFAULT_EXTENSIONS
        extensions = {
            (item if item.startswith(".") else f".{item}").lower()
            for item in raw.split(",")
            if item.strip()
        }
        return frozenset(extensions) or DEFAULT_EXTENSIONS

    def _source_exists(self, collection: str, source: str) -> bool:
        """按文件路径判断是否已入库（skip 模式以文件为粒度跳过）。"""
        rows = self._milvus.client.query(
            collection_name=collection,
            filter=f"source == {_quote(source)}",
            output_fields=["id"],
            limit=1,
        )
        return bool(rows)

    def _delete_by_source(self, collection: str, source: str) -> None:
        """按文件路径删除旧切片，保证 replace 模式以文件为粒度覆盖。"""
        self._milvus.client.delete(
            collection_name=collection,
            filter=f"source == {_quote(source)}",
        )

    def _insert_chunks(
        self,
        collection: str,
        chunks: list[TextChunk],
        file_hash: str,
    ) -> None:
        batch_size = self._settings.ingest_batch_size
        for start in range(0, len(chunks), batch_size):
            window = chunks[start : start + batch_size]
            vectors = self.embedder.embed([chunk.text for chunk in window])
            indexed_at = int(time.time())
            rows = [
                {
                    "embedding": vector,
                    "text": chunk.text,
                    "source": chunk.source,
                    "file_hash": file_hash,
                    "chunk_hash": chunk.chunk_hash,
                    "chunk_index": chunk.chunk_index,
                    "indexed_at": indexed_at,
                }
                for chunk, vector in zip(window, vectors)
            ]
            self._milvus.client.insert(collection_name=collection, data=rows)


def _sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(65536), b""):
            digest.update(block)
    return digest.hexdigest()


def _quote(value: str) -> str:
    """将字符串包装为 Milvus 表达式字面量，转义反斜杠与双引号。"""
    escaped = value.replace("\\", "\\\\").replace('"', '\\"')
    return f'"{escaped}"'
