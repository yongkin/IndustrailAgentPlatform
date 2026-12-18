import sys
import types

import numpy as np
import pytest

from fde_app.config import Settings
from fde_app.embedding import (
    HashEmbedder,
    SentenceTransformerEmbedder,
    build_embedder,
)


class FakeSentenceTransformer:
    """模拟 sentence_transformers.SentenceTransformer 的接口。"""

    def __init__(self, model_name: str) -> None:
        self.model_name = model_name

    def get_sentence_embedding_dimension(self) -> int:
        return 4

    def encode(self, texts, batch_size=32, normalize_embeddings=True, show_progress_bar=False):
        return np.array([[0.1, 0.2, 0.3, 0.4] for _ in texts])


@pytest.fixture
def fake_st_module(monkeypatch):
    module = types.ModuleType("sentence_transformers")
    module.SentenceTransformer = FakeSentenceTransformer
    monkeypatch.setitem(sys.modules, "sentence_transformers", module)
    return module


def test_hash_embedder_deterministic():
    embedder = HashEmbedder(dimension=16)

    first = embedder.embed(["部署验证"])[0]
    second = embedder.embed(["部署验证"])[0]

    assert first == second
    assert len(first) == 16


def test_hash_embedder_normalized():
    embedder = HashEmbedder(dimension=32)

    vector = embedder.embed(["hello milvus"])[0]

    norm = sum(component * component for component in vector) ** 0.5
    assert abs(norm - 1.0) < 1e-6


def test_hash_embedder_empty_text():
    embedder = HashEmbedder(dimension=8)

    assert embedder.embed([""])[0] == [0.0] * 8


def test_sentence_transformer_embedder(fake_st_module):
    embedder = SentenceTransformerEmbedder("all-MiniLM-L6-v2")

    vectors = embedder.embed(["a", "b"])

    assert embedder.dimension == 4
    assert len(vectors) == 2
    assert vectors[0] == pytest.approx([0.1, 0.2, 0.3, 0.4])


def test_build_embedder_hash():
    settings = Settings(_env_file=None, embedding_provider="hash", embedding_dim=16)

    embedder = build_embedder(settings)

    assert isinstance(embedder, HashEmbedder)
    assert embedder.dimension == 16


def test_build_embedder_sentence_transformers(fake_st_module):
    settings = Settings(_env_file=None, embedding_provider="sentence_transformers")

    embedder = build_embedder(settings)

    assert isinstance(embedder, SentenceTransformerEmbedder)
    assert embedder.dimension == 4
