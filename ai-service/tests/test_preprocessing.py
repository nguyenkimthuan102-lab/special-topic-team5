"""Unit tests for Vietnamese normalization, de-obfuscation, and train-serving preprocessing parity."""

from __future__ import annotations

from pathlib import Path

from src.preprocessing.normalizer import strip_vietnamese_diacritics
from src.preprocessing.pipeline import PhoBERTPreprocessor

CONFIG_PATH = Path(__file__).resolve().parents[1] / "configs" / "preprocess_config.json"


def test_deobfuscation_and_elongation() -> None:
    prep = PhoBERTPreprocessor.from_json(CONFIG_PATH, segmenter_override="whitespace")
    out = prep.process("Đồ n.g.u này viết xàm v.c.l nguuuuuuu quá 1000 lần 🖕")
    assert "ngu" in out
    assert "vcl" in out
    assert "tục_tĩu" in out
    assert "nguuuuuuu" not in out
    assert "1000" in out


def test_expanded_deobfuscation_and_slang() -> None:
    prep = PhoBERTPreprocessor.from_json(CONFIG_PATH, segmenter_override="whitespace")
    out = prep.process("Thằng này viết như coin card, del tin nổi vailon cmnr f*ck")
    assert "con cặc" in out
    assert "đéo" in out
    assert "vãi lồn" in out
    assert "con mẹ nó rồi" in out
    assert "fuck" in out


def test_zero_width_homoglyph_and_masking() -> None:
    prep = PhoBERTPreprocessor.from_json(CONFIG_PATH, segmenter_override="whitespace")
    raw = "Xem ngay https://spam.example.com liên hệ @user123 hoặc 0912345678 đ\u200bm"
    out = prep.process(raw)
    assert "<url>" in out
    assert "<user>" in out
    assert "<phone>" in out
    assert "đm" in out


def test_teencode_and_case_preservation() -> None:
    prep = PhoBERTPreprocessor.from_json(CONFIG_PATH, segmenter_override="whitespace")
    out = prep.process("KO chấp nhận đc thái độ NÀY")
    assert "KHÔNG" in out
    assert "được" in out
    assert "NÀY" in out


def test_strip_diacritics_for_augmentation() -> None:
    assert strip_vietnamese_diacritics("Đồ ngu vô học") == "Do ngu vo hoc"


def test_process_batch_and_pyvi_segmenter() -> None:
    prep = PhoBERTPreprocessor.from_json(CONFIG_PATH)
    outputs = prep.process_batch(["Bài viết rất hay", ""])
    assert len(outputs) == 2
    assert "Bài_viết" in outputs[0] or "Bài viết" in outputs[0]
    assert outputs[1] == ""
