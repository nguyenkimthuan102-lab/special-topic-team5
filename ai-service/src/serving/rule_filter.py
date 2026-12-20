"""Layer 1: Sub-millisecond rule filter for unambiguous hard-banned profanity."""

from __future__ import annotations

import re
from typing import Sequence

from src.preprocessing.normalizer import strip_vietnamese_diacritics


class FastRuleFilter:
    def __init__(self, hard_block_regexes: Sequence[str], check_unaccented: bool = False) -> None:
        self._patterns = [re.compile(pat) for pat in hard_block_regexes]
        self.check_unaccented = check_unaccented

    def match_hard_block(self, normalized_text: str) -> str | None:
        """Return matched pattern string if text hits hard-block profanity, else None."""
        if not normalized_text:
            return None

        for pattern in self._patterns:
            match = pattern.search(normalized_text)
            if match:
                return match.group(0)

        if self.check_unaccented:
            unaccented = strip_vietnamese_diacritics(normalized_text)
            if unaccented != normalized_text:
                for pattern in self._patterns:
                    match = pattern.search(unaccented)
                    if match:
                        return match.group(0)

        return None
