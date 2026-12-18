import pytest
from pymilvus.exceptions import MilvusException

from fde_app.config import Settings
from fde_app.milvus_service import MilvusService


def _service(fake_client) -> MilvusService:
    service = MilvusService(Settings(_env_file=None))
    service._client = fake_client
    return service


def test_check_ok(fake_client):
    result = _service(fake_client).check()

    assert result["ok"] is True
    assert result["server_version"] == "v3.0.7-test"
    assert result["collection_count"] == 0
    assert result["latency_ms"] >= 0


def test_smoke_test_full_cycle(fake_client):
    result = _service(fake_client).smoke_test(dimension=4, rows=5)

    assert result["ok"] is True
    assert result["inserted"] == 5
    assert result["search_hits"] == 1
    assert result["cleaned_up"] is True
    assert result["collection"] in fake_client.dropped
    assert result["collection"] not in fake_client.collections


def test_smoke_test_cleans_up_on_failure(fake_client, monkeypatch):
    monkeypatch.setattr("fde_app.milvus_service.time.sleep", lambda _seconds: None)
    fake_client.fail_on_search = True

    with pytest.raises(MilvusException):
        _service(fake_client).smoke_test(dimension=4, rows=2)

    assert len(fake_client.dropped) == 1
    assert fake_client.collections == {}
