"""Lightweight multi-view Vietnamese TF-IDF auxiliary ensemble (LR + LinearSVC + SGD).

Shares ONE multi-view TF-IDF vectorizer (char_wb 2-5 + word 1-3 + unaccented char_wb 3-5)
across 3 diverse linear heads so inference adds < 1 ms CPU latency and ~8 MB disk size,
while significantly boosting PR-AUC, Binary Violation F1, and slang/unaccented recall
when blended with PhoBERT FP32.
"""

from __future__ import annotations

from pathlib import Path
from typing import Any, Sequence

import joblib
import numpy as np
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression, SGDClassifier
from sklearn.pipeline import FeatureUnion
from sklearn.svm import LinearSVC

from src.preprocessing.normalizer import strip_vietnamese_diacritics
from src.training.calibrate import fit_vector_scaling, logits_to_violation_probs


def _unaccented_lower_text(text: str) -> str:
    return strip_vietnamese_diacritics(text).lower()


def _build_multiview_vectorizer() -> FeatureUnion:
    return FeatureUnion(
        [
            (
                "char_wb",
                TfidfVectorizer(
                    analyzer="char_wb",
                    ngram_range=(2, 5),
                    min_df=3,
                    max_features=100000,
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
                    max_features=60000,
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
                    min_df=3,
                    max_features=60000,
                    sublinear_tf=True,
                    lowercase=False,
                ),
            ),
        ]
    )


class VietnameseLexicalAuxiliaryModel:
    """Single multi-view TF-IDF + LogisticRegression returning class logits."""

    def __init__(self, c_value: float = 2.0, class_weight: str | None = None) -> None:
        self.c_value = c_value
        self.class_weight = class_weight
        self.vectorizer = _build_multiview_vectorizer()
        self.clf = LogisticRegression(
            C=c_value,
            max_iter=1000,
            class_weight=class_weight,
            solver="lbfgs",
        )

    def fit(self, normalized_texts: Sequence[str], labels: Sequence[int]) -> "VietnameseLexicalAuxiliaryModel":
        x_mat = self.vectorizer.fit_transform(normalized_texts)
        self.clf.fit(x_mat, np.asarray(labels, dtype=np.int64))
        return self

    def predict_logits(self, normalized_texts: Sequence[str]) -> np.ndarray:
        x_mat = self.vectorizer.transform(normalized_texts)
        logits = self.clf.decision_function(x_mat)
        if logits.ndim == 1:
            return np.stack([-logits, logits], axis=-1).astype(np.float32)
        return np.asarray(logits, dtype=np.float32)


class VietnameseLexicalEnsemble:
    """Shared multi-view TF-IDF with 3 calibrated linear heads (LR, LinearSVC, SGD)."""

    def __init__(
        self,
        weights: tuple[float, float, float] = (0.375, 0.375, 0.25),
    ) -> None:
        # Internal weights among the 3 lexical heads (sum to 1.0);
        # matches overall blend (0.60 PhoBERT + 0.15 LR + 0.15 SVC + 0.10 SGD) when alpha=0.40.
        total = sum(weights)
        self.head_weights = tuple(float(w / total) for w in weights)
        self.vectorizer = _build_multiview_vectorizer()
        self.lr = LogisticRegression(C=2.0, max_iter=1000, solver="lbfgs")
        self.svc = LinearSVC(C=0.4, class_weight="balanced", random_state=42)
        self.sgd = SGDClassifier(loss="modified_huber", alpha=3e-5, max_iter=1000, random_state=42)
        self.calibrations: dict[str, dict[str, Any]] = {}

    def fit(
        self,
        train_normalized_texts: Sequence[str],
        train_labels: Sequence[int],
        val_normalized_texts: Sequence[str],
        val_labels: Sequence[int],
    ) -> "VietnameseLexicalEnsemble":
        y_tr = np.asarray(train_labels, dtype=np.int64)
        y_va = np.asarray(val_labels, dtype=np.int64)

        x_tr = self.vectorizer.fit_transform(train_normalized_texts)
        self.lr.fit(x_tr, y_tr)
        self.svc.fit(x_tr, y_tr)
        self.sgd.fit(x_tr, y_tr)

        x_va = self.vectorizer.transform(val_normalized_texts)
        self.calibrations = {
            "lr": fit_vector_scaling(self._as_2d(self.lr.decision_function(x_va)), y_va),
            "svc": fit_vector_scaling(self._as_2d(self.svc.decision_function(x_va)), y_va),
            "sgd": fit_vector_scaling(self._as_2d(self.sgd.decision_function(x_va)), y_va),
        }
        return self

    @staticmethod
    def _as_2d(logits: np.ndarray) -> np.ndarray:
        arr = np.asarray(logits, dtype=np.float32)
        if arr.ndim == 1:
            return np.stack([-arr, arr], axis=-1)
        return arr

    def predict_calibrated_probs(self, normalized_texts: Sequence[str]) -> np.ndarray:
        """Return weighted calibrated probability distribution over classes."""
        x_mat = self.vectorizer.transform(normalized_texts)
        p_lr, _ = logits_to_violation_probs(self._as_2d(self.lr.decision_function(x_mat)), **self.calibrations["lr"])
        p_svc, _ = logits_to_violation_probs(self._as_2d(self.svc.decision_function(x_mat)), **self.calibrations["svc"])
        p_sgd, _ = logits_to_violation_probs(self._as_2d(self.sgd.decision_function(x_mat)), **self.calibrations["sgd"])
        w_lr, w_svc, w_sgd = self.head_weights
        blended = w_lr * p_lr + w_svc * p_svc + w_sgd * p_sgd
        return blended / np.clip(blended.sum(axis=-1, keepdims=True), 1e-9, None)

    def save(self, path: str | Path) -> Path:
        out = Path(path)
        out.parent.mkdir(parents=True, exist_ok=True)
        joblib.dump(
            {
                "head_weights": self.head_weights,
                "char_vec": self.vectorizer.transformer_list[0][1],
                "word_vec": self.vectorizer.transformer_list[1][1],
                "unaccented_vec": self.vectorizer.transformer_list[2][1],
                "lr": self.lr,
                "svc": self.svc,
                "sgd": self.sgd,
                "calibrations": self.calibrations,
            },
            out,
            compress=3,
        )
        return out

    @classmethod
    def load(cls, path: str | Path) -> "VietnameseLexicalEnsemble":
        data = joblib.load(path)
        obj = cls(weights=tuple(data["head_weights"]))
        obj.vectorizer = FeatureUnion(
            [
                ("char_wb", data["char_vec"]),
                ("word", data["word_vec"]),
                ("unaccented_char", data["unaccented_vec"]),
            ]
        )
        obj.lr = data["lr"]
        obj.svc = data["svc"]
        obj.sgd = data["sgd"]
        obj.calibrations = data["calibrations"]
        return obj
