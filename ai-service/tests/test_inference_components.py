"""Unit tests for ONNX pipeline, Lexical Ensemble, Attitude Detector, Sarcasm Detector, and calibration."""

from __future__ import annotations

import csv
import json
from pathlib import Path
from typing import Any

import numpy as np

from src.preprocessing.pipeline import PhoBERTPreprocessor
from src.serving.decision_engine import ModerationDecisionEngine, ThresholdPolicy
from src.serving.onnx_engine import PhoBERTModerationPipeline, _softmax_calibrated
from src.serving.rule_filter import FastRuleFilter
from src.serving.sarcasm_detector import VietnameseSarcasmDetector, match_sarcasm_pattern
from src.serving.schemas import CommentInput, ModerationAction
from src.training.attitude_detector import VietnameseAttitudeDetector
from src.training.calibrate import logits_to_violation_probs, tune_three_tier_thresholds
from src.training.lexical_aux import VietnameseLexicalEnsemble

CONFIG_PATH = Path(__file__).resolve().parents[1] / "configs" / "preprocess_config.json"


def test_calibration_softmax_and_threshold_tuning() -> None:
    rng = np.random.default_rng(7)
    y = np.array([0] * 160 + [1] * 20 + [2] * 20)
    logits = np.zeros((200, 3), dtype=np.float32)
    logits[y == 0] = rng.normal([2.2, -1.0, -1.5], 0.7, size=(160, 3))
    logits[y == 1] = rng.normal([-0.8, 1.6, -0.3], 0.7, size=(20, 3))
    logits[y == 2] = rng.normal([-1.2, 0.2, 2.2], 0.7, size=(20, 3))

    probs, vprobs = logits_to_violation_probs(
        logits,
        temperature=1.0,
        class_scales=[1.2, 0.95, 0.95],
        class_biases=[0.2, -0.1, -0.1],
    )
    assert np.allclose(probs.sum(axis=-1), 1.0, atol=1e-6)
    assert np.allclose(vprobs, 1.0 - probs[:, 0], atol=1e-6)

    tuned = tune_three_tier_thresholds(vprobs, (y > 0).astype(int), mode="balanced")
    assert 0.05 <= tuned["t_low"] < tuned["t_high"] <= 0.98


def test_lexical_ensemble_save_load_and_prediction_without_torch(tmp_path: Path) -> None:
    texts = [
        "bài viết rất hay cảm ơn bạn",
        "chia sẻ bổ ích quá tuyệt vời",
        "thông tin rõ ràng dễ hiểu lắm",
        "sản phẩm tốt giao hàng nhanh",
        "mày ngu vcl đồ óc chó",
        "địt mẹ thằng mất dạy cút đi",
        "làm ăn như con cặc vãi lồn",
        "thằng rác rưởi ngu si vô học",
        "viết xàm vkl chửi thề quá",
        "đồ ngu dốt biến mẹ đi",
    ] * 4
    labels = [0, 0, 0, 0, 2, 2, 1, 2, 1, 1] * 4

    ens = VietnameseLexicalEnsemble()
    x_tr = ens.vectorizer.fit_transform(texts)
    y_tr = np.asarray(labels, dtype=np.int64)
    ens.lr.fit(x_tr, y_tr)
    ens.svc.fit(x_tr, y_tr)
    ens.sgd.fit(x_tr, y_tr)
    identity_cal = {"temperature": 1.0, "class_scales": [1.0, 1.0, 1.0], "class_biases": [0.0, 0.0, 0.0]}
    ens.calibrations = {"lr": identity_cal, "svc": identity_cal, "sgd": identity_cal}

    probes = ["bài viết rất hay", "địt mẹ thằng ngu vcl"]
    p1 = ens.predict_calibrated_probs(probes)
    saved = ens.save(tmp_path / "lexical_ensemble.joblib")
    loaded = VietnameseLexicalEnsemble.load(saved)
    p2 = loaded.predict_calibrated_probs(probes)

    assert np.allclose(p1, p2, atol=1e-6)
    assert np.allclose(p2.sum(axis=-1), 1.0, atol=1e-6)
    assert (1.0 - p2[1, 0]) > (1.0 - p2[0, 0])


def test_attitude_detector_fit_save_load(tmp_path: Path) -> None:
    clean_texts = [
        "bài giảng rõ ràng dễ hiểu mong thêm ví dụ thực tế",
        "sản phẩm hơi đắt một chút nhưng chất lượng ổn",
        "cảm ơn thầy đã chia sẻ tài liệu chi tiết",
        "mình nghĩ nên bổ sung thêm bài tập cuối chương",
    ] * 4
    hostile_texts = [
        "trình độ kiểu này mà cũng đòi dạy người khác đúng vô dụng",
        "nực cười thật làm ăn chả ra gì cứ thích lên mặt",
        "biết gì mà nói ngồi im cho người lớn làm việc",
        "thùng rỗng kêu to viết nhảm nhí hết sức",
    ] * 4

    texts = clean_texts + hostile_texts
    tox = [0] * len(clean_texts) + [1] * len(hostile_texts)
    con = [1] * len(clean_texts) + [0] * len(hostile_texts)

    mod_probs = np.array(
        [[0.95, 0.03, 0.02]] * len(clean_texts) + [[0.75, 0.18, 0.07]] * len(hostile_texts),
        dtype=np.float64,
    )
    sent_probs = np.array(
        [[0.20, 0.60, 0.20]] * len(clean_texts) + [[0.92, 0.03, 0.05]] * len(hostile_texts),
        dtype=np.float64,
    )

    det = VietnameseAttitudeDetector().fit(texts, tox, con, texts, tox, mod_probs, sent_probs)
    probe_texts = [clean_texts[0], hostile_texts[0]]
    probe_mod = np.array([[0.95, 0.03, 0.02], [0.75, 0.18, 0.07]], dtype=np.float64)
    probe_sent = np.array([[0.20, 0.60, 0.20], [0.92, 0.03, 0.05]], dtype=np.float64)

    tox1, con1 = det.predict(probe_texts, probe_mod, probe_sent)
    saved = det.save(tmp_path / "attitude_detector.joblib")
    loaded = VietnameseAttitudeDetector.load(saved)
    tox2, con2 = loaded.predict(probe_texts, probe_mod, probe_sent)

    assert np.allclose(tox1, tox2, atol=1e-6)
    assert np.allclose(con1, con2, atol=1e-6)
    assert tox2[1] > tox2[0]
    assert con2[0] > con2[1]


def test_sarcasm_detector_sentiment_gated_and_patterns(tmp_path: Path) -> None:
    assert match_sarcasm_pattern("dễ thế mà cũng kêu") == "dismissive_ma_cung"
    assert match_sarcasm_pattern("biết gì mà nói") == "condescending_biet_gi"
    assert match_sarcasm_pattern("cảm ơn bạn rất nhiều") is None

    seed_path = tmp_path / "seed.csv"
    rows = [
        ("dễ thế mà cũng kêu", 1),
        ("có thế mà cũng hỏi", 1),
        ("thế này mà cũng khoe", 1),
        ("vậy mà cũng đòi làm chuyên gia", 1),
        ("biết gì mà nói ngồi im đi", 1),
        ("bớt xàm đi bạn ơi", 1),
        ("sáng mắt chưa nực cười thật", 1),
        ("đúng là vô dụng lên mặt", 1),
        ("bài viết rất hay cảm ơn bạn", 0),
        ("dễ thế mà cũng nghĩ ra được hay quá", 0),
        ("hàng giao hơi chậm một chút mong shop cải thiện", 0),
        ("mình cần hỏi thêm về bài tập này", 0),
        ("tài liệu khá chi tiết và hữu ích", 0),
        ("hôm nay trời đẹp quá", 0),
    ] * 2
    with seed_path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(["text", "label"])
        writer.writerows(rows)

    det = VietnameseSarcasmDetector().fit_from_seed_and_negatives(
        seed_path,
        extra_clean_texts=["cảm ơn thầy rất nhiều", "khóa học rất bổ ích"],
    )
    scores, rules = det.score_batch(
        [
            "dễ thế mà cũng kêu",
            "dễ thế mà cũng nghĩ ra được hay quá",
            "hàng giao hơi chậm một chút mong shop cải thiện",
        ],
        negative_scores=[0.98, 0.01, 0.95],
        constructive_scores=[0.03, 0.20, 0.55],
        positive_scores=[0.01, 0.95, 0.02],
    )
    assert scores[0] >= 0.55 and rules[0] is not None
    assert scores[1] < 0.20 and rules[1] is None
    assert scores[2] < 0.20 and rules[2] is None

    saved = det.save(tmp_path / "sarcasm.joblib")
    loaded = VietnameseSarcasmDetector.load(saved)
    scores2, _ = loaded.score_batch(
        ["dễ thế mà cũng kêu"],
        negative_scores=[0.98],
        constructive_scores=[0.03],
        positive_scores=[0.01],
    )
    assert np.allclose(scores[0], scores2[0], atol=1e-6)


class _FakeTokenizer:
    pad_token_id = 1

    def encode(self, text: str, add_special_tokens: bool = True, truncation: bool = False) -> list[int]:
        tokens = [10 + (abs(hash(w)) % 50) for w in text.split()]
        if "TOXIC_TAIL" in text:
            tokens[-1] = 999
        return [0] + tokens + [2] if add_special_tokens else tokens

    def __call__(
        self,
        texts: list[str],
        max_length: int = 128,
        padding: bool = True,
        truncation: bool = True,
        return_tensors: str = "np",
    ) -> dict[str, np.ndarray]:
        n = len(texts)
        ids = np.ones((n, 4), dtype=np.int64)
        mask = np.ones((n, 4), dtype=np.int64)
        for i, t in enumerate(texts):
            ids[i, 1] = 888 if "mỉa mai" in t or "kêu" in t else 10
        return {"input_ids": ids, "attention_mask": mask}


class _FakeModerationSession:
    def run(self, _outputs: Any, feed: dict[str, np.ndarray]) -> list[np.ndarray]:
        ids = feed["input_ids"]
        logits = np.zeros((ids.shape[0], 3), dtype=np.float32)
        for row_idx in range(ids.shape[0]):
            if 999 in ids[row_idx]:
                logits[row_idx] = [-2.0, 1.5, 3.0]
            else:
                logits[row_idx] = [3.0, -1.5, -2.0]
        return [logits]


class _FakeSentimentSession:
    def run(self, _outputs: Any, feed: dict[str, np.ndarray]) -> list[np.ndarray]:
        ids = feed["input_ids"]
        logits = np.zeros((ids.shape[0], 3), dtype=np.float32)
        for row_idx in range(ids.shape[0]):
            if 888 in ids[row_idx]:
                logits[row_idx] = [4.0, -2.0, -1.0]  # NEGATIVE
            else:
                logits[row_idx] = [-2.0, 3.5, 0.0]  # POSITIVE
        return [logits]


class _StubAttitudeDetector:
    def predict(
        self,
        normalized_texts: list[str],
        mod_probs: np.ndarray,
        sent_probs: np.ndarray,
    ) -> tuple[np.ndarray, np.ndarray]:
        tox = np.array([0.82 if "kêu" in t else 0.05 for t in normalized_texts], dtype=np.float64)
        con = np.array([0.04 if "kêu" in t else 0.75 for t in normalized_texts], dtype=np.float64)
        return tox, con


def test_onnx_pipeline_sliding_window_rule_filter_and_dual_branch(tmp_path: Path) -> None:
    """Verify full PhoBERTModerationPipeline flow (Layer 1, Sliding Window, Sentiment, Attitude) offline."""
    pipeline = PhoBERTModerationPipeline.__new__(PhoBERTModerationPipeline)
    pipeline.bundle_dir = tmp_path
    pipeline.label_names = ["CLEAN", "OFFENSIVE", "HATE"]
    pipeline.max_length = 12
    pipeline.window_stride = 6
    pipeline.temperature = 1.0
    pipeline.class_scales = None
    pipeline.class_biases = None
    pipeline.preprocessor = PhoBERTPreprocessor.from_json(CONFIG_PATH, segmenter_override="whitespace")
    pipeline.rule_filter = FastRuleFilter([r"(?i)\bđịt\s*mẹ\b"], check_unaccented=False)
    pipeline.decision_engine = ModerationDecisionEngine(
        ThresholdPolicy(
            model_version="phobert-unit-test",
            temperature=1.0,
            t_low=0.28,
            t_high=0.88,
            t_attitude=0.26,
        )
    )
    pipeline.tokenizer = _FakeTokenizer()
    pipeline.pad_token_id = 1
    pipeline.lexical_ensemble = None
    pipeline.lexical_alpha = 0.0
    pipeline.session = _FakeModerationSession()
    pipeline.sentiment_session = _FakeSentimentSession()
    pipeline.sentiment_tokenizer = _FakeTokenizer()
    pipeline.sentiment_labels = ["NEGATIVE", "POSITIVE", "NEUTRAL"]
    pipeline.attitude_detector = _StubAttitudeDetector()
    pipeline.sarcasm_detector = None

    long_tail_toxic = " ".join(["bình"] * 20) + " TOXIC_TAIL"
    results = pipeline.predict_batch(
        [
            CommentInput(comment_id="rule_1", text="địt mẹ cút đi"),
            CommentInput(comment_id="clean_1", text="bài viết rất hay"),
            CommentInput(comment_id="long_1", text=long_tail_toxic),
            CommentInput(comment_id="att_1", text="dễ thế mà cũng kêu"),
        ]
    )

    assert len(results) == 4
    # 1. Rule filter short-circuits to AUTO_HIDE_NO_ADMIN
    assert results[0].action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert results[0].trigger_layer == "rule_filter"
    # 2. Clean positive comment kept
    assert results[1].action == ModerationAction.KEEP
    assert results[1].sentiment == "POSITIVE"
    assert results[1].attitude_flag is False
    # 3. Long comment tail caught via sliding-window max-prob pooling
    assert results[2].action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert results[2].violation_score > 0.90
    # 4. Veiled negative attitude caught by Branch B
    assert results[3].action == ModerationAction.REPORT_ADMIN
    assert results[3].trigger_layer == "attitude_detector"
    assert results[3].attitude_flag is True
    assert results[3].sentiment == "NEGATIVE"
    assert results[3].toxic_attitude_score == 0.82
    assert results[3].constructive_score == 0.04


def test_softmax_calibrated_is_numerically_stable() -> None:
    probs = _softmax_calibrated(np.array([[1000.0, 999.0, 998.0]]), temperature=1.0)
    assert np.all(np.isfinite(probs))
    assert np.allclose(probs.sum(axis=-1), 1.0, atol=1e-6)
