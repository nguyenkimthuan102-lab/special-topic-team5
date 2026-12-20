"""Vietnamese text normalization tailored for social comments & PhoBERT.

Key design choices:
- Keep casing (PhoBERT is a cased model; ALL-CAPS carries aggression signal).
- Remove zero-width characters and map Cyrillic homoglyphs to defeat filter evasion.
- De-obfuscate split profanity (e.g. `đ.m`, `v*l`, `n.g.u`) BEFORE punctuation cleanup.
- Map high-signal emojis to Vietnamese tokens rather than deleting them blindly.
"""

from __future__ import annotations

import re
import unicodedata
from typing import Mapping, Sequence

ZERO_WIDTH_RE = re.compile(r"[\u200b\u200c\u200d\u2060\ufeff]")
URL_RE = re.compile(r"(https?://\S+|www\.\S+)", re.IGNORECASE)
EMAIL_RE = re.compile(r"\b[\w.+-]+@[\w-]+\.[\w.-]+\b")
PHONE_RE = re.compile(r"(?<!\d)(?:\+84|0)(?:\d[\s.-]?){8,10}(?!\d)")
MENTION_RE = re.compile(r"@[A-Za-z0-9_.-]+")
ELONGATION_RE = re.compile(r"([^\W\d_])\1{2,}", re.UNICODE)
WHITESPACE_RE = re.compile(r"\s+")


def strip_vietnamese_diacritics(text: str) -> str:
    """Strip Vietnamese tone/diacritic marks (used for training data augmentation)."""
    normalized = unicodedata.normalize("NFD", text)
    without_marks = "".join(ch for ch in normalized if unicodedata.category(ch) != "Mn")
    return without_marks.replace("đ", "d").replace("Đ", "D")


class VietnameseCommentNormalizer:
    def __init__(self, config: Mapping[str, object]) -> None:
        self.unicode_form: str = str(config.get("normalize_unicode", "NFC"))
        self.strip_zero_width: bool = bool(config.get("strip_zero_width", True))
        self.mask_urls: bool = bool(config.get("mask_urls", True))
        self.mask_mentions: bool = bool(config.get("mask_mentions", True))
        self.mask_emails_phones: bool = bool(config.get("mask_emails_phones", True))
        self.reduce_elongation: bool = bool(config.get("reduce_elongation", True))

        raw_patterns: Sequence[Mapping[str, str]] = config.get("deobfuscate_patterns", [])  # type: ignore[assignment]
        self.deobfuscate_rules: list[tuple[re.Pattern[str], str]] = [
            (re.compile(item["pattern"]), item["replacement"]) for item in raw_patterns
        ]
        self.teencode_map: dict[str, str] = {
            k.lower(): v for k, v in dict(config.get("teencode_map", {})).items()  # type: ignore[arg-type]
        }
        self.emoji_map: dict[str, str] = dict(config.get("emoji_map", {}))  # type: ignore[arg-type]
        self.homoglyph_table = str.maketrans(dict(config.get("homoglyph_map", {})))  # type: ignore[arg-type]

    def normalize(self, text: str) -> str:
        if not text:
            return ""

        result = unicodedata.normalize(self.unicode_form, text)

        if self.strip_zero_width:
            result = ZERO_WIDTH_RE.sub("", result)

        if self.homoglyph_table:
            result = result.translate(self.homoglyph_table)

        if self.mask_urls:
            result = URL_RE.sub(" <url> ", result)
        if self.mask_emails_phones:
            result = EMAIL_RE.sub(" <email> ", result)
            result = PHONE_RE.sub(" <phone> ", result)
        if self.mask_mentions:
            result = MENTION_RE.sub(" <user> ", result)

        # Map expressive emojis before stripping/tokenizing
        for emoji_char, token_text in self.emoji_map.items():
            if emoji_char in result:
                result = result.replace(emoji_char, token_text)

        # De-obfuscate masked profanity (e.g. `n.g.u`, `v.c.l`, `đ*m`)
        for pattern, replacement in self.deobfuscate_rules:
            result = pattern.sub(replacement, result)

        # Reduce excessive character elongation (`nguuuuuu` -> `ngu`)
        if self.reduce_elongation:
            result = ELONGATION_RE.sub(r"\1", result)

        # Controlled token-level teencode expansion (preserve original uppercase emphasis if all caps)
        if self.teencode_map:
            tokens = result.split()
            normalized_tokens: list[str] = []
            for tok in tokens:
                # Separate trailing punctuation lightly so `ko,` still maps
                stripped = tok.strip(".,!?;:()[]{}\"'")
                lower_key = stripped.lower()
                if stripped and lower_key in self.teencode_map:
                    mapped = self.teencode_map[lower_key]
                    if stripped.isupper() and len(stripped) > 1:
                        mapped = mapped.upper()
                    tok = tok.replace(stripped, mapped, 1)
                normalized_tokens.append(tok)
            result = " ".join(normalized_tokens)

        return WHITESPACE_RE.sub(" ", result).strip()
