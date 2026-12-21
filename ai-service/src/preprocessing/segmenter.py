"""Pluggable Vietnamese word segmenter for PhoBERT.

PhoBERT expects multi-syllable words joined with underscores (e.g. `vô_học`, `mọi_người`).
- `pyvi`: Pure Python/Cython, lightweight, zero JVM dependency -> recommended for Docker CPU serving.
- `vncorenlp`: Exact RDRSegmenter used during PhoBERT pre-training -> requires Java (JVM).
- `whitespace`: Fallback for offline unit tests when optional segmenter packages are absent.
"""

from __future__ import annotations

from typing import Protocol


class WordSegmenter(Protocol):
    def segment(self, text: str) -> str: ...


class PyViSegmenter:
    def __init__(self) -> None:
        from pyvi import ViTokenizer

        self._tokenizer = ViTokenizer

    def segment(self, text: str) -> str:
        if not text:
            return ""
        return str(self._tokenizer.tokenize(text))


class VnCoreNLPSegmenter:
    def __init__(self, save_dir: str = "artifacts/vncorenlp") -> None:
        import py_vncorenlp

        self._model = py_vncorenlp.VnCoreNLP(annotators=["wseg"], save_dir=save_dir)

    def segment(self, text: str) -> str:
        if not text:
            return ""
        sentences = self._model.word_segment(text)
        return " ".join(sentences)


class WhitespaceSegmenter:
    def segment(self, text: str) -> str:
        return " ".join(text.split())


def build_segmenter(name: str = "pyvi", vncorenlp_dir: str = "artifacts/vncorenlp") -> WordSegmenter:
    key = name.strip().lower()
    if key == "pyvi":
        return PyViSegmenter()
    if key == "vncorenlp":
        return VnCoreNLPSegmenter(save_dir=vncorenlp_dir)
    if key == "whitespace":
        return WhitespaceSegmenter()
    raise ValueError(f"Unsupported word segmenter: {name!r}. Choose pyvi|vncorenlp|whitespace.")
