from pathlib import Path

from fastapi.testclient import TestClient

import fde_app.api as api_module
from fde_app.api import app

client = TestClient(app)


def test_root():
    response = client.get("/")

    assert response.status_code == 200
    assert response.json()["app"] == "fde-deploy-test"


def test_health_does_not_need_milvus():
    response = client.get("/health")

    assert response.status_code == 200
    assert response.json()["status"] == "ok"


def test_milvus_health_ok(monkeypatch):
    monkeypatch.setattr(
        api_module.milvus, "check", lambda: {"ok": True, "server_version": "v3.0.7"}
    )

    response = client.get("/health/milvus")

    assert response.status_code == 200
    assert response.json()["server_version"] == "v3.0.7"


def test_milvus_health_unavailable(monkeypatch):
    def boom():
        raise ConnectionError("connection refused")

    monkeypatch.setattr(api_module.milvus, "check", boom)

    response = client.get("/health/milvus")

    assert response.status_code == 503
    assert response.json()["detail"]["error_type"] == "ConnectionError"


def test_smoke_test_endpoint(monkeypatch):
    monkeypatch.setattr(
        api_module.milvus,
        "smoke_test",
        lambda dimension, rows: {"ok": True, "dimension": dimension, "rows": rows},
    )

    response = client.post("/smoke-test?dimension=16&rows=4")

    assert response.status_code == 200
    assert response.json()["dimension"] == 16


def test_smoke_test_validates_params():
    response = client.post("/smoke-test?dimension=1")

    assert response.status_code == 422


def test_ingest_endpoint(monkeypatch):
    class FakeIngest:
        def ingest_path(self, path, **kwargs):
            return {"ok": True, "path": path, "options": kwargs}

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())

    response = client.post(
        "/ingest",
        json={"path": "docs", "mode": "replace", "chunk_size": 500, "overlap": 50},
    )

    assert response.status_code == 200
    body = response.json()
    assert body["path"] == "docs"
    assert body["options"]["mode"] == "replace"


def test_ingest_error_mapping(monkeypatch):
    class FakeIngest:
        def ingest_path(self, path, **kwargs):
            raise PermissionError("路径必须在白名单之下")

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())

    response = client.post("/ingest", json={"path": ".."})

    assert response.status_code == 403
    assert response.json()["detail"]["error_type"] == "PermissionError"


def test_ingest_validates_params():
    response = client.post("/ingest", json={"path": "", "chunk_size": 10})

    assert response.status_code == 422


def test_search_endpoint(monkeypatch):
    class FakeIngest:
        def search(self, query, **kwargs):
            return {"ok": True, "query": query, "count": 0, "hits": []}

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())

    response = client.post("/search", json={"query": "部署验证", "top_k": 3})

    assert response.status_code == 200
    assert response.json()["query"] == "部署验证"


def test_search_missing_collection_maps_404(monkeypatch):
    class FakeIngest:
        def search(self, query, **kwargs):
            raise FileNotFoundError("集合不存在")

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())

    response = client.post("/search", json={"query": "x"})

    assert response.status_code == 404


def test_ui_page():
    response = client.get("/ui")

    assert response.status_code == 200
    assert "text/html" in response.headers["content-type"]
    assert "FDE 向量入库工作台" in response.text


def test_ingest_upload(monkeypatch, tmp_path):
    captured = {}

    class FakeIngest:
        def ingest_path(self, path, **kwargs):
            root = Path(path)
            captured["path"] = root
            captured["options"] = kwargs
            captured["files"] = sorted(
                item.relative_to(root).as_posix() for item in root.rglob("*") if item.is_file()
            )
            captured["content"] = (root / "docs" / "a.txt").read_text(encoding="utf-8")
            return {"ok": True, "files_indexed": 2}

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())
    monkeypatch.setattr(api_module.settings, "ingest_root", str(tmp_path))

    response = client.post(
        "/ingest/upload",
        data={"mode": "replace", "chunk_size": 500, "overlap": 50},
        files=[
            ("files", ("docs/a.txt", b"hello", "text/plain")),
            ("files", ("docs/sub/b.md", b"world", "text/markdown")),
        ],
    )

    assert response.status_code == 200
    body = response.json()
    assert body["upload"]["files_received"] == 2
    assert captured["files"] == ["docs/a.txt", "docs/sub/b.md"]
    assert captured["content"] == "hello"
    assert captured["options"]["mode"] == "replace"
    assert not captured["path"].exists()
    assert not (tmp_path / "_uploads").exists()


def test_ingest_upload_rejects_traversal(monkeypatch, tmp_path):
    monkeypatch.setattr(api_module.settings, "ingest_root", str(tmp_path))

    response = client.post(
        "/ingest/upload",
        files=[("files", ("../evil.txt", b"x", "text/plain"))],
    )

    assert response.status_code == 400
    assert response.json()["detail"]["error_type"] == "ValueError"


def test_ingest_upload_size_limit(monkeypatch, tmp_path):
    class FakeIngest:
        def ingest_path(self, path, **kwargs):
            raise AssertionError("超过大小上限时不应执行入库")

    monkeypatch.setattr(api_module, "get_ingest_service", lambda: FakeIngest())
    monkeypatch.setattr(api_module.settings, "ingest_root", str(tmp_path))
    monkeypatch.setattr(api_module.settings, "ingest_upload_max_mb", 1)

    response = client.post(
        "/ingest/upload",
        files=[("files", ("big.txt", b"x" * (1024 * 1024 + 1), "text/plain"))],
    )

    assert response.status_code == 413
    assert not (tmp_path / "_uploads").exists()


def test_ingest_upload_requires_files():
    response = client.post("/ingest/upload", data={"mode": "skip"})

    assert response.status_code == 422
