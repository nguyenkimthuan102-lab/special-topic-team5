"""Unit tests verifying 3-tier post-moderation routing, attitude gate, and Layer 1 rule filter."""

from __future__ import annotations

import pytest

from src.serving.decision_engine import ModerationDecisionEngine, ThresholdPolicy
from src.serving.rule_filter import FastRuleFilter
from src.serving.schemas import ModerationAction


def _make_engine(t_attitude: float | None = None) -> ModerationDecisionEngine:
    return ModerationDecisionEngine(
        ThresholdPolicy(
            model_version="phobert-test-0.3.1",
            temperature=1.0,
            t_low=0.35,
            t_high=0.85,
            t_attitude=t_attitude,
        )
    )


def test_invalid_thresholds_raise_value_error() -> None:
    with pytest.raises(ValueError, match="Invalid thresholds"):
        ModerationDecisionEngine(
            ThresholdPolicy(model_version="bad", temperature=1.0, t_low=0.9, t_high=0.5)
        )


def test_clean_comment_is_kept() -> None:
    engine = _make_engine()
    res = engine.decide(
        comment_id="c1",
        violation_score=0.12,
        calibrated_probs={"CLEAN": 0.88, "OFFENSIVE": 0.10, "HATE": 0.02},
        latency_ms=11.0,
    )
    assert res.action == ModerationAction.KEEP
    assert res.recommended_action == ModerationAction.KEEP
    assert res.is_violation is False
    assert res.auto_hide is False
    assert res.notify_admin is False


def test_gray_zone_reports_to_admin_without_auto_hide() -> None:
    engine = _make_engine()
    res = engine.decide(
        comment_id="c2",
        violation_score=0.62,
        calibrated_probs={"CLEAN": 0.38, "OFFENSIVE": 0.50, "HATE": 0.12},
        latency_ms=12.5,
    )
    assert res.action == ModerationAction.REPORT_ADMIN
    assert res.recommended_action == ModerationAction.REPORT_ADMIN
    assert res.is_violation is True
    assert res.auto_hide is False
    assert res.notify_admin is True


def test_high_confidence_recommends_auto_hide_no_admin() -> None:
    engine = _make_engine()
    res = engine.decide(
        comment_id="c3",
        violation_score=0.93,
        calibrated_probs={"CLEAN": 0.07, "OFFENSIVE": 0.23, "HATE": 0.70},
        latency_ms=10.2,
    )
    assert res.action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert res.recommended_action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert res.is_violation is True
    assert res.auto_hide is True
    assert res.notify_admin is False


def test_hard_block_rule_triggers_auto_hide_no_admin() -> None:
    rf = FastRuleFilter([r"(?i)\b(địt\s*mẹ|đm\s*mày)\b"])
    matched = rf.match_hard_block("đm mày cút đi")
    assert matched is not None

    engine = _make_engine()
    res = engine.decide(
        comment_id="c4",
        violation_score=1.0,
        calibrated_probs={"CLEAN": 0.0, "OFFENSIVE": 0.0, "HATE": 1.0},
        latency_ms=0.3,
        trigger_layer="rule_filter",
        hard_match=matched,
    )
    assert res.action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert res.recommended_action == ModerationAction.AUTO_HIDE_NO_ADMIN
    assert res.trigger_layer == "rule_filter"
    assert res.auto_hide is True
    assert res.notify_admin is False


def test_rule_filter_does_not_false_positive_clean_vietnamese() -> None:
    rf = FastRuleFilter(
        [
            r"(?i)\b(địt\s*mẹ|đụ\s*mẹ|đm\s*mày|lồn\s*mẹ|cặc\s*mày)\b",
            r"(?i)\b(địt\s*con\s*mẹ|đụ\s*má|địt\s*cụ\s*mày)\b",
            r"(?i)\b(con\s*cặc|cái\s*lồn|mặt\s*lồn|đầu\s*buồi)\b",
            r"(?i)\b(đồ\s*óc\s*chó|súc\s*vật|chó\s*đẻ)\b",
        ],
        check_unaccented=False,
    )
    assert rf.match_hard_block("còn các chú thì sao, cháu còn đi học") is None
    assert rf.match_hard_block("Chia ra cho dễ hiểu và ăn hạt óc chó") is None
    assert rf.match_hard_block("đồ óc chó cút đi") is not None
    assert rf.match_hard_block("đụ má mày") is not None


def test_decision_engine_class_prior_offsets() -> None:
    engine = ModerationDecisionEngine(
        ThresholdPolicy(
            model_version="test-v2",
            temperature=1.0,
            t_low=0.40,
            t_high=0.90,
            class_prior_offsets=(0.0, 0.6, 0.4),
        )
    )
    res = engine.decide(
        comment_id="c_off",
        violation_score=0.52,
        calibrated_probs={"CLEAN": 0.48, "OFFENSIVE": 0.42, "HATE": 0.10},
        latency_ms=5.0,
    )
    assert res.predicted_label == "OFFENSIVE"


def test_decision_engine_dual_branch_attitude_vs_polite_negative() -> None:
    engine = ModerationDecisionEngine(
        ThresholdPolicy(
            model_version="test-v3-dual",
            temperature=1.0,
            t_low=0.28,
            t_high=0.88,
            t_attitude=0.40,
        )
    )
    polite = engine.decide(
        comment_id="neg_polite",
        violation_score=0.05,
        calibrated_probs={"CLEAN": 0.95, "OFFENSIVE": 0.03, "HATE": 0.02},
        latency_ms=15.0,
        sentiment="NEGATIVE",
        negative_score=0.92,
        toxic_attitude_score=0.10,
        constructive_score=0.82,
    )
    assert polite.action == ModerationAction.KEEP
    assert polite.sentiment == "NEGATIVE"
    assert polite.attitude_flag is False

    hostile = engine.decide(
        comment_id="neg_hostile",
        violation_score=0.14,
        calibrated_probs={"CLEAN": 0.86, "OFFENSIVE": 0.09, "HATE": 0.05},
        latency_ms=15.0,
        sentiment="NEGATIVE",
        negative_score=0.96,
        toxic_attitude_score=0.65,
        constructive_score=0.12,
    )
    assert hostile.action == ModerationAction.REPORT_ADMIN
    assert hostile.recommended_action == ModerationAction.REPORT_ADMIN
    assert hostile.is_violation is True
    assert hostile.auto_hide is False
    assert hostile.notify_admin is True
    assert hostile.attitude_flag is True
    assert hostile.trigger_layer == "attitude_detector"


def test_attitude_gate_blocks_low_negative_unless_strongly_confident() -> None:
    engine = ModerationDecisionEngine(
        ThresholdPolicy(
            model_version="test-gate",
            temperature=1.0,
            t_low=0.28,
            t_high=0.88,
            t_attitude=0.26,
        )
    )
    gated_out = engine.decide(
        comment_id="neutral_low_att",
        violation_score=0.05,
        calibrated_probs={"CLEAN": 0.95, "OFFENSIVE": 0.03, "HATE": 0.02},
        latency_ms=10.0,
        sentiment="NEUTRAL",
        negative_score=0.15,
        toxic_attitude_score=0.35,
        constructive_score=0.20,
    )
    assert gated_out.action == ModerationAction.KEEP
    assert gated_out.attitude_flag is False

    strong_override = engine.decide(
        comment_id="neutral_high_att",
        violation_score=0.05,
        calibrated_probs={"CLEAN": 0.95, "OFFENSIVE": 0.03, "HATE": 0.02},
        latency_ms=10.0,
        sentiment="NEUTRAL",
        negative_score=0.15,
        toxic_attitude_score=0.60,
        constructive_score=0.10,
    )
    assert strong_override.action == ModerationAction.REPORT_ADMIN
    assert strong_override.attitude_flag is True
