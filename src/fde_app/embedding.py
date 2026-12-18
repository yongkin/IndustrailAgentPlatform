"""文本向量化：sentence-transformers 本地模型与确定性哈希两种实现。"""

from __future__ import annotations

import hashlib
import math
from typing import Protocol, Sequence

from .config import Settings


class Embedder(Protocol):
    """向量化接口：dimension 需与目标集合的向量维度一致。"""

    name: str
    dimension: int

    def embed(self, texts: Sequence[str]) -> list[list[float]]: ...


class HashEmbedder:
    """确定性哈希向量：字符 n-gram 哈希投影后归一化。

    不具备真实语义能力，适用于无模型环境下的入库/检索链路验证。
    """

    def __init__(self, dimension: int = 256, ngram_range: tuple[int, int] = (2, 3)) -> None:
        self.dimension = dimension
        self.name = f"hash-{dimension}"
        self._ngram_range = ngram_range

    def embed(self, texts: Sequence[str]) -> list[list[float]]:
        return [self._embed_one(text) for text in texts]

    def _embed_one(self, text: str) -> list[float]:
        vector = [0.0] * self.dimension
        normalized = " ".join(text.lower().split())
        if not normalized:
            return vector
        for gram in self._iter_grams(normalized):
            digest = hashlib.blake2b(gram.encode("utf-8"), digest_size=8).digest()
            value = int.from_bytes(digest, "big")
            sign = 1.0 if (value >> 63) & 1 else -1.0
            vector[value % self.dimension] += sign
        norm = math.sqrt(sum(component * component for component in vector))
        if norm > 0:
            vector = [component / norm for component in vector]
        return vector

    def _iter_grams(self, text: str):
        low, high = self._ngram_range
        for size in range(low, high + 1):
            for start in range(len(text) - size + 1):
                yield text[start : start + size]


class SentenceTransformerEmbedder:
    """本地 sentence-transformers 模型，输出已归一化的向量。"""

    def __init__(self, model_name: str, batch_size: int = 32) -> None:
        try:
            from sentence_transformers import SentenceTransformer
        except ImportError as exc:  # pragma: no cover - 依赖缺失路径按环境触发
            raise RuntimeError(
                "未安装 sentence-transformers，请执行 pip install -e \".[ml]\"，"
                "或设置 EMBEDDING_PROVIDER=hash 使用无模型模式"
            ) from exc
        self._model = SentenceTransformer(model_name)
        self._batch_size = batch_size
        self.dimension = int(self._model.get_sentence_embedding_dimension())
        self.name = f"st-{model_name}"

    def embed(self, texts: Sequence[str]) -> list[list[float]]:
        vectors = self._model.encode(
            list(texts),
            batch_size=self._batch_size,
            normalize_embeddings=True,
            show_progress_bar=False,
        )
        return [vector.tolist() for vector in vectors]


def build_embedder(settings: Settings) -> Embedder:
    """按配置构建 Embedder；未知 provider 直接报错。"""
    if settings.embedding_provider == "sentence_transformers":
        return SentenceTransformerEmbedder(settings.embedding_model)
    if settings.embedding_provider == "hash":
        return HashEmbedder(settings.embedding_dim)
    raise ValueError(f"不支持的 EMBEDDING_PROVIDER: {settings.embedding_provider}")
