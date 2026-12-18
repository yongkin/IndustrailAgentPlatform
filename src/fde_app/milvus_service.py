"""Milvus 连接封装：连通性检查、集合浏览、全链路冒烟测试。"""

from __future__ import annotations

import random
import time
import uuid
from typing import Any

from pymilvus import MilvusClient
from pymilvus.exceptions import MilvusException

from .config import Settings


class MilvusService:
    """对 pymilvus MilvusClient 的轻量封装，连接按需创建并复用。"""

    def __init__(self, settings: Settings) -> None:
        self._settings = settings
        self._client: MilvusClient | None = None

    @property
    def client(self) -> MilvusClient:
        if self._client is None:
            kwargs: dict[str, Any] = {
                "uri": self._settings.milvus_uri,
                "timeout": self._settings.milvus_timeout,
            }
            if self._settings.milvus_token:
                kwargs["token"] = self._settings.milvus_token
            if self._settings.milvus_db_name:
                kwargs["db_name"] = self._settings.milvus_db_name
            self._client = MilvusClient(**kwargs)
        return self._client

    def reset(self) -> None:
        """丢弃缓存的连接，下次访问时重建（配置变更或连接损坏后使用）。"""
        if self._client is not None:
            try:
                self._client.close()
            except Exception:  # noqa: BLE001 - 关闭失败不影响重置
                pass
            self._client = None

    def check(self) -> dict[str, Any]:
        """验证连通性，返回服务端信息与往返耗时。"""
        start = time.perf_counter()
        collection_names = self.client.list_collections()
        latency_ms = round((time.perf_counter() - start) * 1000, 2)

        server_version = "unknown"
        try:
            server_version = self.client.get_server_version() or server_version
        except Exception:  # noqa: BLE001 - 版本号获取失败不影响连通性结论
            pass

        return {
            "ok": True,
            "uri": self._settings.milvus_uri,
            "db_name": self._settings.milvus_db_name,
            "server_version": server_version,
            "latency_ms": latency_ms,
            "collection_count": len(collection_names),
        }

    def list_collections(self) -> list[str]:
        return sorted(self.client.list_collections())

    def smoke_test(self, dimension: int = 8, rows: int = 10) -> dict[str, Any]:
        """建临时集合 -> 写入随机向量 -> 相似度检索 -> 删除，验证完整读写链路。"""
        collection = f"fde_smoke_{uuid.uuid4().hex[:8]}"
        start = time.perf_counter()
        result: dict[str, Any] = {"ok": False, "collection": collection}

        try:
            self.client.create_collection(
                collection_name=collection,
                dimension=dimension,
                primary_field_name="id",
                id_type="int",
                auto_id=True,
                vector_field_name="embedding",
                metric_type="COSINE",
            )
            data = [{"embedding": _random_vector(dimension)} for _ in range(rows)]
            insert_result = self.client.insert(collection_name=collection, data=data)

            self.client.load_collection(collection_name=collection)
            hits = self._search_with_retry(collection, _random_vector(dimension))

            result.update(
                ok=True,
                inserted=insert_result.get("insert_count", rows),
                search_hits=len(hits),
                duration_ms=round((time.perf_counter() - start) * 1000, 2),
            )
        finally:
            try:
                self.client.drop_collection(collection_name=collection)
                result["cleaned_up"] = True
            except Exception:  # noqa: BLE001 - 清理失败只记录，不掩盖主流程结果
                result["cleaned_up"] = False
        return result

    def _search_with_retry(
        self,
        collection: str,
        vector: list[float],
        attempts: int = 20,
    ) -> list[Any]:
        """刚写入的数据可能尚未对检索可见：使用强一致读，空结果或异常时重试。"""
        last_error: MilvusException | None = None
        last_hits: list[Any] = []
        for _ in range(attempts):
            try:
                hits = self.client.search(
                    collection_name=collection,
                    data=[vector],
                    limit=3,
                    output_fields=["id"],
                    consistency_level="Strong",
                )[0]
            except MilvusException as exc:
                last_error = exc
                time.sleep(0.5)
                continue
            if hits:
                return hits
            last_hits = hits
            time.sleep(0.5)
        if last_error is not None:
            raise last_error
        return last_hits


def _random_vector(dimension: int) -> list[float]:
    return [random.random() for _ in range(dimension)]
