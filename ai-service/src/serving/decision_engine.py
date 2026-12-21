"""Layer 3: 3-tier post-moderation decision router.

Business policy:
- violation_score < t_low                -> KEEP (no hide, no admin report)
- t_low <= violation_score < t_high      -> REPORT_ADMIN (keep visible or flag, send report to Admin queue)
- violation_score >= t_high              -> AUTO_HIDE_NO_ADMIN (high-confidence advisory; backend/admin decides enforcement)
"""

from __future__ import annotations

from dataclasses import dataclass

from src.serving.schemas import ModerationAction, ModerationResult


@dataclass(frozen=True)
class ThresholdPolicy:
    model_version: str
    temperature: float
    t_low: float
    t_high: float
    class_prior_offsets: tuple[float, ...] | None = None
    t_attitude: float | None = None


class ModerationDecisionEngine:
    def __init__(self, policy: ThresholdPolicy) -> None:
        if not (0.0 <= policy.t_low < policy.t_high <= 1.0):
            raise ValueError(f"Invalid thresholds: t_low={policy.t_low}, t_high={policy.t_high}")
        self.policy = policy

    def _select_predicted_label(self, calibrated_probs: dict[str, float]) -> str:
        if not calibrated_probs:
            return "CLEAN"
        offsets = self.policy.class_prior_offsets
        if offsets is not None and len(offsets) == len(calibrated_probs):
            import math

            best_lbl = "CLEAN"
            best_score = -1e18
            for (lbl, prob), off in zip(calibrated_probs.items(), offsets):
                val = math.log(max(float(prob), 1e-7)) + float(off)
                if val > best_score:
                    best_score = val
                    best_lbl = lbl
            return best_lbl
        return max(calibrated_probs, key=calibrated_probs.get)

    def decide(
        self,
        comment_id: str,
        violation_score: float,
        calibrated_probs: dict[str, float],
        latency_ms: float,
        trigger_layer: str = "phobert_onnx",
        hard_match: str | None = None,
        sentiment: str | None = None,
        negative_score: float | None = None,
        sentiment_probs: dict[str, float] | None = None,
        toxic_attitude_score: float | None = None,
        constructive_score: float | None = None,
    ) -> ModerationResult:
        score = float(min(max(violation_score, 0.0), 1.0))
        predicted_label = self._select_predicted_label(calibrated_probs)

        att_extras = {
            "sentiment": sentiment,
            "negative_score": round(float(negative_score), 4) if negative_score is not None else None,
            "sentiment_probs": (
                {k: round(float(v), 4) for k, v in sentiment_probs.items()} if sentiment_probs is not None else None
            ),
            "toxic_attitude_score": (
                round(float(toxic_attitude_score), 4) if toxic_attitude_score is not None else None
            ),
            "constructive_score": (
                round(float(constructive_score), 4) if constructive_score is not None else None
            ),
        }

        if hard_match is not None or score >= self.policy.t_high:
            return ModerationResult(
                comment_id=comment_id,
                model_version=self.policy.model_version,
                action=ModerationAction.AUTO_HIDE_NO_ADMIN,
                is_violation=True,
                auto_hide=True,
                notify_admin=False,
                violation_score=round(score, 4),
                predicted_label=predicted_label,
                calibrated_probs={k: round(v, 4) for k, v in calibrated_probs.items()},
                trigger_layer=trigger_layer,
                reason=(
                    f"Matched hard-block rule ({hard_match}); auto-hidden without admin escalation."
                    if hard_match is not None
                    else f"High-confidence violation (score={score:.3f} >= {self.policy.t_high}); auto-hidden without admin report."
                ),
                latency_ms=round(latency_ms, 2),
                attitude_flag=bool(
                    self.policy.t_attitude is not None
                    and toxic_attitude_score is not None
                    and toxic_attitude_score >= self.policy.t_attitude
                ),
                **att_extras,
            )

        if score >= self.policy.t_low:
            att_flagged = bool(
                self.policy.t_attitude is not None
                and toxic_attitude_score is not None
                and toxic_attitude_score >= self.policy.t_attitude
            )
            return ModerationResult(
                comment_id=comment_id,
                model_version=self.policy.model_version,
                action=ModerationAction.REPORT_ADMIN,
                is_violation=True,
                auto_hide=False,
                notify_admin=True,
                violation_score=round(score, 4),
                predicted_label=predicted_label,
                calibrated_probs={k: round(v, 4) for k, v in calibrated_probs.items()},
                trigger_layer=trigger_layer,
                reason=f"Suspected violation ({self.policy.t_low} <= score={score:.3f} < {self.policy.t_high}); reported to admin queue.",
                latency_ms=round(latency_ms, 2),
                attitude_flag=att_flagged,
                **att_extras,
            )

        # Dual-branch veiled negative/toxic attitude escalation (never auto-hides; reports to Admin).
        # Gate neutral/positive comments unless toxic_attitude_score itself is strongly confident (>= 0.50).
        attitude_triggered = bool(
            self.policy.t_attitude is not None
            and toxic_attitude_score is not None
            and toxic_attitude_score >= self.policy.t_attitude
            and (negative_score is None or negative_score >= 0.40 or toxic_attitude_score >= 0.50)
        )
        if attitude_triggered:
            neg_txt = f", negative={negative_score:.3f}" if negative_score is not None else ""
            return ModerationResult(
                comment_id=comment_id,
                model_version=self.policy.model_version,
                action=ModerationAction.REPORT_ADMIN,
                is_violation=True,
                auto_hide=False,
                notify_admin=True,
                violation_score=round(score, 4),
                predicted_label=predicted_label,
                calibrated_probs={k: round(v, 4) for k, v in calibrated_probs.items()},
                trigger_layer="attitude_detector",
                reason=(
                    f"Negative/toxic attitude detected (toxic_attitude={toxic_attitude_score:.3f} >= "
                    f"{self.policy.t_attitude}{neg_txt}); reported to admin queue."
                ),
                latency_ms=round(latency_ms, 2),
                attitude_flag=True,
                **att_extras,
            )

        clean_reason = f"Clean comment (score={score:.3f} < {self.policy.t_low})."
        if sentiment == "NEGATIVE" and negative_score is not None and negative_score >= 0.65:
            clean_reason = (
                f"Polite/non-toxic negative feedback (sentiment=NEGATIVE {negative_score:.2f}, "
                f"violation={score:.3f}); kept visible."
            )

        return ModerationResult(
            comment_id=comment_id,
            model_version=self.policy.model_version,
            action=ModerationAction.KEEP,
            is_violation=False,
            auto_hide=False,
            notify_admin=False,
            violation_score=round(score, 4),
            predicted_label=predicted_label,
            calibrated_probs={k: round(v, 4) for k, v in calibrated_probs.items()},
            trigger_layer=trigger_layer,
            reason=clean_reason,
            latency_ms=round(latency_ms, 2),
            attitude_flag=False,
            **att_extras,
        )
