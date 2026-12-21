"""Veiled Toxicity & Negative Attitude Detector trained on UIT-ViCTSD + neural features.

Combines:
1. Multi-view TF-IDF lexical heads trained on UIT-ViCTSD (Toxicity + Constructiveness).
2. Neural features from PhoBERT Moderation (`CLEAN/OFFENSIVE/HATE`) and PhoBERT Vietnamese
   Sentiment (`NEG/POS/NEU`) via a regularized meta-fusion classifier.

This distinguishes:
- Polite negative feedback (high `negative_score`, low `toxic_attitude_score`) -> KEEP + NEGATIVE tag
- Hostile / sarcastic / demeaning negative attitude without swear words (high `toxic_attitude_score`)
  -> REPORT_ADMIN with clear attitude reason (never falsely auto-hidden).
"""

from __future__ import annotations

from pathlib import Path
from typing import Sequence

import joblib
import numpy as np
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import FeatureUnion
from sklearn.svm import LinearSVC

from src.preprocessing.normalizer import strip_vietnamese_diacritics


def _unaccented_lower_text(text: str) -> str:
    return strip_vietnamese_diacritics(text).lower()


def _build_attitude_vectorizer() -> FeatureUnion:
    return FeatureUnion(
        [
            (
                "char_wb",
                TfidfVectorizer(
                    analyzer="char_wb",
                    ngram_range=(2, 5),
                    min_df=2,
                    max_features=80000,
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
                    max_features=50000,
                    sublinear_tf=True,
                    lowercase=True,
                    token_pattern=r"(?u)\b\w+\b",
                ),
            ),
            (
                "unaccented_char",
                TfidfVectorizer(
                    preprocessor=_unaccented_lower_text,
                    analyzer="char_wb",
                    ngram_range=(3, 5),
                    min_df=2,
                    max_features=50000,
                    sublinear_tf=True,
                    lowercase=False,
                ),
            ),
        ]
    )


def _sigmoid(x: np.ndarray) -> np.ndarray:
    return 1.0 / (1.0 + np.exp(-np.clip(x, -30.0, 30.0)))


class VietnameseAttitudeDetector:
    """Predicts `toxic_attitude_score` (veiled/hostile negative toxicity) and `constructive_score`."""

    def __init__(self, meta_c: float = 0.5) -> None:
        self.meta_c = meta_c
        self.vectorizer = _build_attitude_vectorizer()
        self.tox_lr = LogisticRegression(C=2.0, max_iter=1000, class_weight="balanced", solver="lbfgs")
        self.tox_svc = LinearSVC(C=0.4, class_weight="balanced", random_state=42)
        self.con_lr = LogisticRegression(C=1.5, max_iter=1000, solver="lbfgs")
        self.meta_tox = LogisticRegression(C=meta_c, max_iter=1000, solver="lbfgs")

    def _build_meta_features(
        self,
        mod_probs: np.ndarray,
        sent_probs: np.ndarray,
        lex_tox_lr: np.ndarray,
        lex_tox_svc: np.ndarray,
        con_prob: np.ndarray,
    ) -> np.ndarray:
        """Build 11 compact, leak-free fusion features."""
        # mod_probs: [CLEAN, OFFENSIVE, HATE]
        # sent_probs: [NEG, POS, NEU]
        vscore = (1.0 - mod_probs[:, 0]).reshape(-1, 1)
        neg_minus_pos = (sent_probs[:, 0] - sent_probs[:, 1]).reshape(-1, 1)
        return np.hstack(
            [
                mod_probs,
                vscore,
                sent_probs,
                neg_minus_pos,
                lex_tox_lr.reshape(-1, 1),
                lex_tox_svc.reshape(-1, 1),
                con_prob.reshape(-1, 1),
            ]
        ).astype(np.float64)

    def fit(
        self,
        train_normalized_texts: Sequence[str],
        train_toxicity: Sequence[int],
        train_constructiveness: Sequence[int],
        val_normalized_texts: Sequence[str],
        val_toxicity: Sequence[int],
        val_mod_probs: np.ndarray,
        val_sent_probs: np.ndarray,
    ) -> "VietnameseAttitudeDetector":
        y_tr_tox = np.asarray(train_toxicity, dtype=np.int64)
        y_tr_con = np.asarray(train_constructiveness, dtype=np.int64)
        y_va_tox = np.asarray(val_toxicity, dtype=np.int64)

        # 1. Fit lexical models strictly on ViCTSD Train
        x_tr = self.vectorizer.fit_transform(train_normalized_texts)
        self.tox_lr.fit(x_tr, y_tr_tox)
        self.tox_svc.fit(x_tr, y_tr_tox)
        self.con_lr.fit(x_tr, y_tr_con)

        # 2. Fit compact 11-feature meta-fusion strictly on ViCTSD Val (unbiased OOF lexical scores!)
        x_va = self.vectorizer.transform(val_normalized_texts)
        va_lex_lr = self.tox_lr.decision_function(x_va)
        va_lex_svc = self.tox_svc.decision_function(x_va)
        va_con_p = self.con_lr.predict_proba(x_va)[:, 1]

        x_meta = self._build_meta_features(val_mod_probs, val_sent_probs, va_lex_lr, va_lex_svc, va_con_p)
        self.meta_tox.fit(x_meta, y_va_tox)
        return self

    def predict(
        self,
        normalized_texts: Sequence[str],
        mod_probs: np.ndarray,
        sent_probs: np.ndarray,
    ) -> tuple[np.ndarray, np.ndarray]:
        """Return `(toxic_attitude_scores, constructive_scores)` in `[0, 1]`."""
        x_mat = self.vectorizer.transform(normalized_texts)
        lex_lr = self.tox_lr.decision_function(x_mat)
        lex_svc = self.tox_svc.decision_function(x_mat)
        con_p = self.con_lr.predict_proba(x_mat)[:, 1]
        x_meta = self._build_meta_features(mod_probs, sent_probs, lex_lr, lex_svc, con_p)
        tox_p = self.meta_tox.predict_proba(x_meta)[:, 1]
        return np.asarray(tox_p, dtype=np.float64), np.asarray(con_p, dtype=np.float64)

    def save(self, path: str | Path) -> Path:
        out = Path(path)
        out.parent.mkdir(parents=True, exist_ok=True)
        joblib.dump(
            {
                "meta_c": self.meta_c,
                "char_vec": self.vectorizer.transformer_list[0][1],
                "word_vec": self.vectorizer.transformer_list[1][1],
                "unaccented_vec": self.vectorizer.transformer_list[2][1],
                "tox_lr": self.tox_lr,
                "tox_svc": self.tox_svc,
                "con_lr": self.con_lr,
                "meta_tox": self.meta_tox,
            },
            out,
            compress=3,
        )
        return out

    @classmethod
    def load(cls, path: str | Path) -> "VietnameseAttitudeDetector":
        data = joblib.load(path)
        obj = cls(meta_c=float(data["meta_c"]))
        obj.vectorizer = FeatureUnion(
            [
                ("char_wb", data["char_vec"]),
                ("word", data["word_vec"]),
                ("unaccented_char", data["unaccented_vec"]),
            ]
        )
        obj.tox_lr = data["tox_lr"]
        obj.tox_svc = data["tox_svc"]
        obj.con_lr = data["con_lr"]
        obj.meta_tox = data["meta_tox"]
        return obj
