"""Unified preprocessing pipeline guaranteeing train-serving parity."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Mapping, Sequence

from src.preprocessing.normalizer import VietnameseCommentNormalizer
from src.preprocessing.segmenter import WordSegmenter, build_segmenter


class PhoBERTPreprocessor:
    def __init__(
        self,
        config: Mapping[str, object],
        segmenter: WordSegmenter | None = None,
    ) -> None:
        self.config = dict(config)
        self.normalizer = VietnameseCommentNormalizer(self.config)
        self.segmenter = segmenter or build_segmenter(str(self.config.get("segmenter", "pyvi")))

    @classmethod
    def from_json(
        cls,
        config_path: str | Path,
        segmenter_override: str | None = None,
    ) -> "PhoBERTPreprocessor":
        with Path(config_path).open("r", encoding="utf-8") as f:
            config = json.load(f)
        if segmenter_override:
            config["segmenter"] = segmenter_override
        return cls(config=config)

    def process(self, text: str) -> str:
        normalized = self.normalizer.normalize(text)
        if not normalized:
            return ""
        return self.segmenter.segment(normalized)

    def process_batch(self, texts: Sequence[str]) -> list[str]:
        return [self.process(t) for t in texts]
