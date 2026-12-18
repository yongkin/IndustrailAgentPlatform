from fde_app.config import Settings


def test_defaults():
    settings = Settings(_env_file=None)

    assert settings.app_name == "fde-deploy-test"
    assert settings.milvus_uri == "http://localhost:19530"
    assert settings.milvus_token == ""
    assert settings.milvus_db_name == "default"
    assert settings.app_port == 8000
    assert settings.ingest_parser == "unstructured"


def test_env_override(monkeypatch):
    monkeypatch.setenv("MILVUS_URI", "http://milvus.internal:19530")
    monkeypatch.setenv("MILVUS_TOKEN", "root:secret")
    monkeypatch.setenv("MILVUS_TIMEOUT", "3")

    settings = Settings(_env_file=None)

    assert settings.milvus_uri == "http://milvus.internal:19530"
    assert settings.milvus_token == "root:secret"
    assert settings.milvus_timeout == 3.0
