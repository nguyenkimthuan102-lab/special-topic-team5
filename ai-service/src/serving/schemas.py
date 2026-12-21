"""Pydantic schemas for comment moderation requests, results, and legacy /score compatibility."""

from __future__ import annotations

from enum import Enum

from pydantic import BaseModel, Field, computed_field, field_validator


class ModerationAction(str, Enum):
    KEEP = "KEEP"
    REPORT_ADMIN = "REPORT_ADMIN"
    AUTO_HIDE_NO_ADMIN = "AUTO_HIDE_NO_ADMIN"


class CommentInput(BaseModel):
    comment_id: str = Field(..., min_length=1, max_length=128)
    text: str = Field(..., min_length=1, max_length=20000)
    user_id: str | None = Field(default=None, max_length=128)
    post_id: str | None = Field(default=None, max_length=128)

    @field_validator("comment_id", "text")
    @classmethod
    def _reject_blank(cls, value: str) -> str:
        if not value.strip():
            raise ValueError("must not be empty or whitespace only")
        return value


class BatchModerationRequest(BaseModel):
    comments: list[CommentInput] = Field(..., min_length=1, max_length=128)


class ModerationResult(BaseModel):
    comment_id: str
    model_version: str
    action: ModerationAction = Field(
        ...,
        description=(
            "Advisory action recommended by the moderation model "
            "(KEEP, REPORT_ADMIN, AUTO_HIDE_NO_ADMIN). AI Service never deletes or hides comments directly."
        ),
    )
    is_violation: bool
    auto_hide: bool
    notify_admin: bool
    violation_score: float = Field(..., ge=0.0, le=1.0)
    predicted_label: str
    calibrated_probs: dict[str, float]
    trigger_layer: str
    reason: str
    latency_ms: float
    # Dual-branch Sentiment & Veiled Negative/Toxic Attitude outputs
    sentiment: str | None = None
    negative_score: float | None = Field(default=None, ge=0.0, le=1.0)
    sentiment_probs: dict[str, float] | None = None
    toxic_attitude_score: float | None = Field(default=None, ge=0.0, le=1.0)
    constructive_score: float | None = Field(default=None, ge=0.0, le=1.0)
    attitude_flag: bool = False

    @computed_field(
        description=(
            "Explicit advisory action recommendation matching `action`. "
            "Backend and Admin make the final enforcement decision."
        )
    )
    @property
    def recommended_action(self) -> ModerationAction:
        return self.action


class ScoreRequest(BaseModel):
    """Backwards-compatible request schema for POST /score."""

    text: str = Field(..., min_length=1, max_length=20000, description="Text content to evaluate")
    comment_id: str | None = Field(default=None, min_length=1, max_length=128)

    @field_validator("text")
    @classmethod
    def _reject_blank_text(cls, value: str) -> str:
        if not value.strip():
            raise ValueError("text must not be empty or whitespace only")
        return value

    @field_validator("comment_id")
    @classmethod
    def _reject_blank_comment_id(cls, value: str | None) -> str | None:
        if value is not None and not value.strip():
            raise ValueError("comment_id must not be empty or whitespace only")
        return value


class ScoreResponse(BaseModel):
    """Backwards-compatible /score response preserving legacy fields and full PhoBERT outputs."""

    # Legacy BrainMemo /score fields (IPhoBertClient contract)
    score: float = Field(..., ge=0.0, le=1.0, description="Violation probability score [0, 1]")
    flagged: bool = Field(..., description="Whether content is flagged as a violation by the model")
    label: str = Field(..., description="Predicted moderation label")
    model: str = Field(..., description="Model version identifier")

    # Full PhoBERT dual-branch moderation fields
    comment_id: str
    model_version: str
    action: ModerationAction
    recommended_action: ModerationAction
    is_violation: bool
    auto_hide: bool
    notify_admin: bool
    violation_score: float = Field(..., ge=0.0, le=1.0)
    predicted_label: str
    calibrated_probs: dict[str, float]
    trigger_layer: str
    reason: str
    latency_ms: float
    sentiment: str | None = None
    negative_score: float | None = Field(default=None, ge=0.0, le=1.0)
    sentiment_probs: dict[str, float] | None = None
    toxic_attitude_score: float | None = Field(default=None, ge=0.0, le=1.0)
    constructive_score: float | None = Field(default=None, ge=0.0, le=1.0)
    attitude_flag: bool = False

    @classmethod
    def from_moderation_result(cls, result: ModerationResult) -> "ScoreResponse":
        return cls(
            score=result.violation_score,
            flagged=result.is_violation,
            label=result.predicted_label,
            model=result.model_version,
            comment_id=result.comment_id,
            model_version=result.model_version,
            action=result.action,
            recommended_action=result.recommended_action,
            is_violation=result.is_violation,
            auto_hide=result.auto_hide,
            notify_admin=result.notify_admin,
            violation_score=result.violation_score,
            predicted_label=result.predicted_label,
            calibrated_probs=result.calibrated_probs,
            trigger_layer=result.trigger_layer,
            reason=result.reason,
            latency_ms=result.latency_ms,
            sentiment=result.sentiment,
            negative_score=result.negative_score,
            sentiment_probs=result.sentiment_probs,
            toxic_attitude_score=result.toxic_attitude_score,
            constructive_score=result.constructive_score,
            attitude_flag=result.attitude_flag,
        )
