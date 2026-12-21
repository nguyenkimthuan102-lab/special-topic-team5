"""Backwards-compatible schema exports for BrainMemo ai-service."""

from src.serving.schemas import (
    BatchModerationRequest,
    CommentInput,
    ModerationAction,
    ModerationResult,
    ScoreRequest,
    ScoreResponse,
)

__all__ = [
    "BatchModerationRequest",
    "CommentInput",
    "ModerationAction",
    "ModerationResult",
    "ScoreRequest",
    "ScoreResponse",
]
