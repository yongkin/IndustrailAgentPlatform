import pytest

from fde_app.config import Settings
from fde_app.embedding import HashEmbedder
from fde_app.ingest import IngestService
from fde_app.milvus_service import MilvusService


class FakeIndexParams:
    """占位索引参数容器。"""

    def __init__(self) -> None:
        self.entries: list[dict] = []

    def add_index(self, **kwargs) -> None:
        self.entries.append(kwargs)


class FakeIngestClient:
    """内存版 MilvusClient，覆盖入库/检索所需的接口。"""

    def __init__(self) -> None:
        self.collections: dict[str, list[dict]] = {}
        self.loaded: set[str] = set()
        self.deleted_filters: list[str] = []
        self.dimension = 8

    def has_collection(self, collection_name: str) -> bool:
        return collection_name in self.collections

    def describe_collection(self, collection_name: str) -> dict:
        return {
            "collection_name": collection_name,
            "fields": [{"name": "embedding", "params": {"dim": self.dimension}}],
        }

    def create_collection(self, collection_name: str, schema=None, index_params=None) -> None:
        self.collections[collection_name] = []

    def prepare_index_params(self) -> "FakeIndexParams":
        return FakeIndexParams()

    def load_collection(self, collection_name: str) -> None:
        self.loaded.add(collection_name)

    def query(self, collection_name: str, filter: str, output_fields=None, limit=1) -> list:
        field, value = _parse_filter(filter)
        rows = [row for row in self.collections[collection_name] if row.get(field) == value]
        return rows[:limit]

    def delete(self, collection_name: str, filter: str) -> None:
        self.deleted_filters.append(filter)
        field, value = _parse_filter(filter)
        self.collections[collection_name] = [
            row for row in self.collections[collection_name] if row.get(field) != value
        ]

    def insert(self, collection_name: str, data: list[dict]) -> dict:
        self.collections[collection_name].extend(data)
        return {"insert_count": len(data)}

    def search(
        self,
        collection_name: str,
        data,
        limit: int,
        output_fields=None,
        consistency_level=None,
    ) -> list:
        rows = self.collections.get(collection_name, [])
        return [
            [
                {
                    "distance": 1.0,
                    "entity": {
                        "text": row["text"],
                        "source": row["source"],
                        "chunk_index": row["chunk_index"],
                    },
                }
                for row in rows[:limit]
            ]
        ]


def _parse_filter(filter_expression: str) -> tuple[str, str]:
    """解析形如 'field == "value"' 的简单表达式。"""
    field, _, rest = filter_expression.partition("==")
    value = rest.strip().split('"')[1]
    return field.strip(), value


def _service(tmp_path, client, **overrides) -> IngestService:
    params = {
        "_env_file": None,
        "ingest_root": str(tmp_path),
        "embedding_provider": "hash",
        "embedding_dim": 8,
        "ingest_batch_size": 2,
        "ingest_parser": "native",
    }
    params.update(overrides)
    settings = Settings(**params)
    milvus = MilvusService(settings)
    milvus._client = client
    return IngestService(settings, milvus, embedder=HashEmbedder(dimension=8))


def _write_docs(tmp_path):
    (tmp_path / "a.md").write_text("段落一。\n\n段落二。", encoding="utf-8")
    sub = tmp_path / "sub"
    sub.mkdir()
    (sub / "b.txt").write_text("子目录内容。", encoding="utf-8")


def test_ingest_indexes_files(tmp_path):
    client = FakeIngestClient()
    _write_docs(tmp_path)

    result = _service(tmp_path, client).ingest_path(str(tmp_path))

    assert result["ok"] is True
    assert result["files_scanned"] == 2
    assert result["files_indexed"] == 2
    assert result["chunks_inserted"] >= 2
    assert client.collections["fde_documents"]
    assert "fde_documents" in client.loaded


def test_ingest_skip_is_idempotent(tmp_path):
    client = FakeIngestClient()
    _write_docs(tmp_path)
    service = _service(tmp_path, client)
    service.ingest_path(str(tmp_path))
    count_after_first = len(client.collections["fde_documents"])

    second = service.ingest_path(str(tmp_path))

    assert second["files_skipped"] == 2
    assert second["chunks_inserted"] == 0
    assert len(client.collections["fde_documents"]) == count_after_first


def test_ingest_replace_updates_existing(tmp_path):
    client = FakeIngestClient()
    _write_docs(tmp_path)
    service = _service(tmp_path, client)
    service.ingest_path(str(tmp_path))
    (tmp_path / "a.md").write_text("改写后的内容。", encoding="utf-8")

    result = service.ingest_path(str(tmp_path), mode="replace")

    assert result["ok"] is True
    assert client.deleted_filters
    sources = [row["source"] for row in client.collections["fde_documents"]]
    assert sources.count("a.md") == 1
    texts = [row["text"] for row in client.collections["fde_documents"] if row["source"] == "a.md"]
    assert texts == ["改写后的内容。"]


def test_ingest_continues_on_bad_file(tmp_path):
    client = FakeIngestClient()
    (tmp_path / "good.md").write_text("正常内容。", encoding="utf-8")
    (tmp_path / "bad.txt").write_bytes(b"\xff\xfe\x00binary")

    result = _service(tmp_path, client).ingest_path(str(tmp_path))

    assert result["files_indexed"] == 1
    assert result["files_failed"] == 1
    assert result["ok"] is False
    assert result["errors"][0]["file"] == "bad.txt"


def test_ingest_rejects_path_outside_root(tmp_path):
    outside = tmp_path.parent
    client = FakeIngestClient()

    with pytest.raises(PermissionError):
        _service(tmp_path, client).ingest_path(str(outside))


def test_ingest_missing_directory(tmp_path):
    client = FakeIngestClient()

    with pytest.raises(FileNotFoundError):
        _service(tmp_path, client).ingest_path(str(tmp_path / "missing"))


def test_ensure_collection_dimension_mismatch(tmp_path):
    client = FakeIngestClient()
    client.collections["fde_documents"] = []
    client.dimension = 16
    settings = Settings(
        _env_file=None, ingest_root=str(tmp_path), embedding_provider="hash", embedding_dim=8
    )
    milvus = MilvusService(settings)
    milvus._client = client
    service = IngestService(settings, milvus, embedder=HashEmbedder(dimension=8))

    with pytest.raises(ValueError):
        service.ensure_collection("fde_documents", dimension=8)


def test_search_returns_hits(tmp_path):
    client = FakeIngestClient()
    _write_docs(tmp_path)
    service = _service(tmp_path, client)
    service.ingest_path(str(tmp_path))

    result = service.search("段落一", top_k=3)

    assert result["count"] >= 1
    assert result["hits"][0]["source"] in {"a.md", "sub/b.txt"}


def test_search_missing_collection(tmp_path):
    client = FakeIngestClient()

    with pytest.raises(FileNotFoundError):
        _service(tmp_path, client).search("查询")
