"""共享测试夹具：内存版 Milvus 客户端与配置缓存清理。"""

import pytest

from fde_app.config import get_settings


class FakeMilvusClient:
    """内存版 MilvusClient，用于无服务端环境下的单元测试。"""

    def __init__(self) -> None:
        self.collections: dict[str, list] = {}
        self.dropped: list[str] = []
        self.calls: list[tuple[str, str]] = []
        self.fail_on_search = False

    def list_collections(self) -> list[str]:
        return list(self.collections)

    def get_server_version(self) -> str:
        return "v3.0.7-test"

    def create_collection(self, collection_name: str, **kwargs) -> None:
        self.calls.append(("create", collection_name))
        self.collections[collection_name] = []

    def insert(self, collection_name: str, data: list) -> dict:
        self.calls.append(("insert", collection_name))
        self.collections[collection_name].extend(data)
        return {"insert_count": len(data)}

    def load_collection(self, collection_name: str) -> None:
        self.calls.append(("load", collection_name))

    def search(self, collection_name: str, data, limit, output_fields=None, **kwargs) -> list:
        self.calls.append(("search", collection_name))
        if self.fail_on_search:
            from pymilvus.exceptions import MilvusException

            raise MilvusException(message="search failed")
        return [[{"id": 1, "distance": 0.9}]]

    def drop_collection(self, collection_name: str) -> None:
        self.calls.append(("drop", collection_name))
        self.dropped.append(collection_name)
        self.collections.pop(collection_name, None)

    def close(self) -> None:
        pass


@pytest.fixture(autouse=True)
def _clear_settings_cache():
    get_settings.cache_clear()
    yield
    get_settings.cache_clear()


@pytest.fixture
def fake_client() -> FakeMilvusClient:
    return FakeMilvusClient()
