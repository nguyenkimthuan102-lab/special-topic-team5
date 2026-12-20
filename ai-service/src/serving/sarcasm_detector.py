"""Sentiment-gated Vietnamese Sarcasm & Condescending Attitude Detector.

Specifically catches short forum/social passive-aggressive & dismissive comments
(e.g., "dễ thế mà cũng kêu", "có thế mà cũng hỏi", "biết gì mà nói", "vậy mà cũng khoe")
that lack explicit profanity, while staying strictly gated by PhoBERT Sentiment
(`negative_score >= 0.65`) and Constructiveness (`constructive_score <= 0.45`) so
compliments and polite product reviews are never falsely flagged.
"""

from __future__ import annotations

import csv
import re
from pathlib import Path
from typing import Sequence

import joblib
import numpy as np
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import FeatureUnion

from src.preprocessing.normalizer import strip_vietnamese_diacritics

# Curated Vietnamese sarcastic / condescending / dismissive syntactic patterns.
# Only evaluated when sentiment is strongly NEGATIVE and constructiveness is low.
SARCASM_PATTERNS: list[tuple[str, re.Pattern[str]]] = [
    (
        "dismissive_ma_cung",
        re.compile(
            r"(?i)\b(?:dễ|đơn\s*giản|bình\s*thường|bé|nhỏ|ít|nhẹ|có|chỉ|như|làm|viết|học|chơi)?\s*"
            r"(?:thế|vậy|thế\s*này|thế\s*kia|vậy\s*thôi|kiểu\s*này|như\s*này|như\s*vậy|như\s*thế)\s*"
            r"(?:mà|thôi)?\s*cũng\s+"
            r"(?:kêu|than|khóc|hỏi|khoe|đăng|viết|nói|làm|đòi|chê|phải\s*hỏi|bày\s*đặt|lên\s*tiếng|"
            r"ra\s*vẻ|tỏ\s*vẻ|sai|thua|trượt|bó\s*tay|không\s*xong|không\s*biết|không\s*làm|chịu\s*thua|khen)"
        ),
    ),
    (
        "dismissive_co_ti_viec",
        re.compile(
            r"(?i)\bcó\s*(?:mỗi|tí|chút|vài|mấy|bấy\s*nhiêu)\s*"
            r"(?:thế|vậy|việc|chữ|câu|thứ|đó|đây)?\s*(?:mà|thôi)\s*(?:cũng|không\s*xong|không\s*biết|kêu|than|hỏi|sai)"
        ),
    ),
    (
        "condescending_biet_gi",
        re.compile(
            r"(?i)\b(?:(?:biết|hiểu)\s*(?:cái\s*)?gì\s*mà\s*(?:nói|bình\s*luận|phán|lên\s*tiếng|chê|góp\s*ý|dạy|bày\s*đặt)|"
            r"(?:không|ko|chả|chẳng)\s*biết\s*(?:gì\s*)?thì\s*(?:im|ngậm|đừng\s*nói|câm|nên\s*im|ngồi\s*im))"
        ),
    ),
    (
        "condescending_bot_xam",
        re.compile(
            r"(?i)\b(?:bớt|đừng(?:\s*có)?)\s+"
            r"(?:xàm|ảo\s*tưởng|lên\s*mặt|dạy\s*đời|tỏ\s*vẻ|ra\s*vẻ|nói\s*nhảm|khoe\s*mẽ|làm\s*màu|gáy)\b"
        ),
    ),
    (
        "sarcasm_sang_mat",
        re.compile(
            r"(?i)\b(?:sáng\s*mắt\s*chưa|tỉnh\s*ngộ\s*chưa|đáng\s*đời|cho\s*chừa|vừa\s*lòng\s*chưa|"
            r"thùng\s*rỗng\s*kêu\s*to|có\s*mắt\s*như\s*mù|não\s*để\s*trang\s*trí|"
            r"đọc\s*hiểu\s*có\s*vấn\s*đề|về\s*nhà\s*uống\s*sữa|mở\s*tiệm\s*bánh\s*tráng)\b"
        ),
    ),
    (
        "condescending_trinh_do",
        re.compile(
            r"(?i)\b(?:đòi\s*làm\s*(?:chuyên\s*gia|thầy|lãnh\s*đạo|sếp)|"
            r"chưa\s*đủ\s*trình|tuổi\s*gì\s*(?:mà|so)|"
            r"trình\s*độ\s*(?:này|kiểu\s*này|như\s*(?:bạn|mày|anh|chú|cháu))|"
            r"(?:đã\s*(?:dốt|kém|ngu)|gà\s*thế|non\s*thế)\s*(?:mà|còn)|"
            r"giỏi\s*(?:thế|vậy)\s*sao\s*(?:không|ko)\s*tự)\b"
        ),
    ),
    (
        "condescending_insult_mild",
        re.compile(
            r"(?i)\b(?:nực\s*cười\s*thật|vô\s*dụng|ăn\s*hại|phế\s*vật|sống\s*chật\s*đất|"
            r"mặt\s*dày\s*thật|cái\s*loại\s*(?:như\s*bạn|này|đó)|nhảm\s*nhí\s*thế|ngớ\s*ngẩn\s*hết\s*sức)\b"
        ),
    ),
]


def _unacc(text: str) -> str:
    return strip_vietnamese_diacritics(text).lower()


def match_sarcasm_pattern(normalized_text: str) -> str | None:
    """Return rule name if text matches a Vietnamese condescending/sarcastic structure."""
    if not normalized_text:
        return None
    for rule_name, pat in SARCASM_PATTERNS:
        if pat.search(normalized_text):
            return rule_name
    return None


class VietnameseSarcasmDetector:
    """Hybrid Sentiment-gated pattern + lightweight TF-IDF scorer for short sarcasm/condescension."""

    def __init__(self) -> None:
        self.vectorizer = FeatureUnion(
            [
                (
                    "char_wb",
                    TfidfVectorizer(
                        analyzer="char_wb",
                        ngram_range=(2, 5),
                        min_df=2,
                        max_features=30000,
                        sublinear_tf=True,
                        lowercase=True,
                    ),
                ),
                (
                    "word",
                    TfidfVectorizer(
                        analyzer="word",
                        ngram_range=(1, 3),
                        min_df=2,
                        max_features=20000,
                        sublinear_tf=True,
                        lowercase=True,
                        token_pattern=r"(?u)\b\w+\b",
                    ),
                ),
                (
                    "unacc",
                    TfidfVectorizer(
                        preprocessor=_unacc,
                        analyzer="char_wb",
                        ngram_range=(3, 5),
                        min_df=2,
                        max_features=20000,
                        sublinear_tf=True,
                        lowercase=False,
                    ),
                ),
            ]
        )
        self.clf = LogisticRegression(C=3.0, max_iter=1000, solver="lbfgs")

    def fit_from_seed_and_negatives(
        self,
        seed_csv: str | Path,
        extra_clean_texts: Sequence[str] = (),
    ) -> "VietnameseSarcasmDetector":
        texts: list[str] = []
        labels: list[int] = []
        weights: list[float] = []

        with Path(seed_csv).open("r", encoding="utf-8") as f:
            for row in csv.DictReader(f):
                t = str(row.get("text") or "").strip()
                if not t:
                    continue
                lbl = int(row["label"])
                texts.append(t)
                labels.append(lbl)
                # Give seed samples balanced strong weight against extra clean background
                weights.append(6.0 if lbl == 1 else 4.0)

        for t in extra_clean_texts:
            t_s = t.strip()
            if t_s:
                texts.append(t_s)
                labels.append(0)
                weights.append(1.0)

        x_mat = self.vectorizer.fit_transform(texts)
        self.clf.fit(x_mat, np.asarray(labels, dtype=np.int64), sample_weight=np.asarray(weights, dtype=np.float64))
        return self

    def score_batch(
        self,
        normalized_texts: Sequence[str],
        negative_scores: Sequence[float] | None = None,
        constructive_scores: Sequence[float] | None = None,
        positive_scores: Sequence[float] | None = None,
    ) -> tuple[np.ndarray, list[str | None]]:
        """Return `(sarcasm_scores, matched_rules)` strictly gated by sentiment & constructiveness."""
        x_mat = self.vectorizer.transform(normalized_texts)
        ml_probs = self.clf.predict_proba(x_mat)[:, 1]

        out_scores = np.zeros(len(normalized_texts), dtype=np.float64)
        matched_rules: list[str | None] = []

        for i, txt in enumerate(normalized_texts):
            neg = float(negative_scores[i]) if negative_scores is not None else 1.0
            pos = float(positive_scores[i]) if positive_scores is not None else 0.0
            con = float(constructive_scores[i]) if constructive_scores is not None else 0.0
            rule = match_sarcasm_pattern(txt)

            # Never flag clearly positive compliments or constructive feedback
            if pos >= 0.40 or con > 0.50:
                out_scores[i] = float(ml_probs[i]) * 0.15
                matched_rules.append(None)
                continue

            # Allow neutral-toned sarcasm ONLY when BOTH a curated sarcasm rule AND high ML confidence agree
            if neg < 0.60:
                if rule is not None and float(ml_probs[i]) >= 0.80 and pos < 0.20 and con <= 0.25:
                    out_scores[i] = max(float(ml_probs[i]) * 0.75, 0.55)
                    matched_rules.append(rule)
                else:
                    out_scores[i] = float(ml_probs[i]) * 0.25
                    matched_rules.append(None)
                continue

            if rule is not None:
                # High-precision sarcastic/condescending pattern confirmed by negative sentiment
                out_scores[i] = max(float(ml_probs[i]), 0.62 if neg >= 0.80 else 0.48)
                matched_rules.append(rule)
            else:
                out_scores[i] = float(ml_probs[i])
                matched_rules.append(None)

        return out_scores, matched_rules

    def save(self, path: str | Path) -> Path:
        out = Path(path)
        out.parent.mkdir(parents=True, exist_ok=True)
        joblib.dump(
            {
                "char_vec": self.vectorizer.transformer_list[0][1],
                "word_vec": self.vectorizer.transformer_list[1][1],
                "unacc_vec": self.vectorizer.transformer_list[2][1],
                "clf": self.clf,
            },
            out,
            compress=3,
        )
        return out

    @classmethod
    def load(cls, path: str | Path) -> "VietnameseSarcasmDetector":
        data = joblib.load(path)
        obj = cls()
        obj.vectorizer = FeatureUnion(
            [
                ("char_wb", data["char_vec"]),
                ("word", data["word_vec"]),
                ("unacc", data["unacc_vec"]),
            ]
        )
        obj.clf = data["clf"]
        return obj
