"""FastAPI endpoint, X-Internal-Api-Key auth, batch validation, readiness, and UI/Docs flag tests."""

from __future__ import annotations

from pathlib import Path
from typing import Sequence

from fastapi.testclient import TestClient

from app.main import app as entrypoint_app
from src.serving.app import create_app
from src.serving.decision_engine import ModerationDecisionEngine, ThresholdPolicy
from src.serving.schemas import CommentInput, ModerationAction, ModerationResult

TEST_API_KEY = "unit-test-internal-api-key-9f8e7d6c"

REQUIRED_RESPONSE_FIELDS = {
    "comment_id",
    "predicted_label",
    "violation_score",
    "calibrated_probs",
    "recommended_action",
    "action",
    "is_violation",
    "auto_hide",
    "notify_admin",
    "trigger_layer",
    "sentiment",
    "negative_score",
    "sentiment_probs",
    "toxic_attitude_score",
    "constructive_score",
    "attitude_flag",
    "reason",
    "model_version",
    "latency_ms",
}


class _StubPipeline:
    """Deterministic stub pipeline exercising KEEP, REPORT_ADMIN (mod + attitude), and AUTO_HIDE_NO_ADMIN."""

    def __init__(self, bundle_dir: Path | None = None) -> None:
        self.bundle_dir = bundle_dir or Path(".")
        self.lexical_ensemble = object()
        self.lexical_alpha = 0.35
        self.attitude_detector = object()
        self.sarcasm_detector = object()
        self.sentiment_session = object()
        self.decision_engine = ModerationDecisionEngine(
            ThresholdPolicy(
                model_version="phobert-v2-mod-0.3.1-dual-sarcasm",
                temperature=1.0,
                t_low=0.28,
                t_high=0.88,
                t_attitude=0.26,
            )
        )

    def predict_batch(self, items: Sequence[CommentInput]) -> list[ModerationResult]:
        out: list[ModerationResult] = []
        for item in items:
            lower = item.text.lower()
            if "địt mẹ" in lower:
                out.append(
                    self.decision_engine.decide(
                        comment_id=item.comment_id,
                        violation_score=1.0,
                        calibrated_probs={"CLEAN": 0.0, "OFFENSIVE": 0.0, "HATE": 1.0},
                        latency_ms=1.2,
                        trigger_layer="rule_filter",
                        hard_match="địt mẹ",
                        sentiment="NEGATIVE",
                        negative_score=1.0,
                        sentiment_probs={"NEGATIVE": 1.0, "POSITIVE": 0.0, "NEUTRAL": 0.0},
                        toxic_attitude_score=0.95,
                        constructive_score=0.01,
                    )
                )
            elif "kêu" in lower:
                out.append(
                    self.decision_engine.decide(
                        comment_id=item.comment_id,
                        violation_score=0.08,
                        calibrated_probs={"CLEAN": 0.92, "OFFENSIVE": 0.06, "HATE": 0.02},
                        latency_ms=18.5,
                        trigger_layer="phobert_onnx+lexical_ensemble",
                        sentiment="NEGATIVE",
                        negative_score=0.97,
                        sentiment_probs={"NEGATIVE": 0.97, "POSITIVE": 0.01, "NEUTRAL": 0.02},
                        toxic_attitude_score=0.96,
                        constructive_score=0.03,
                    )
                )
            elif "vkl" in lower:
                out.append(
                    self.decision_engine.decide(
                        comment_id=item.comment_id,
                        violation_score=0.65,
                        calibrated_probs={"CLEAN": 0.35, "OFFENSIVE": 0.52, "HATE": 0.13},
                        latency_ms=15.0,
                        trigger_layer="phobert_onnx+lexical_ensemble",
                        sentiment="NEGATIVE",
                        negative_score=0.85,
                        sentiment_probs={"NEGATIVE": 0.85, "POSITIVE": 0.05, "NEUTRAL": 0.10},
                        toxic_attitude_score=0.45,
                        constructive_score=0.05,
                    )
                )
            else:
                out.append(
                    self.decision_engine.decide(
                        comment_id=item.comment_id,
                        violation_score=0.03,
                        calibrated_probs={"CLEAN": 0.97, "OFFENSIVE": 0.02, "HATE": 0.01},
                        latency_ms=12.4,
                        trigger_layer="phobert_onnx+lexical_ensemble",
                        sentiment="POSITIVE",
                        negative_score=0.02,
                        sentiment_probs={"NEGATIVE": 0.02, "POSITIVE": 0.94, "NEUTRAL": 0.04},
                        toxic_attitude_score=0.04,
                        constructive_score=0.81,
                    )
                )
        return out


def _make_client(**kwargs: object) -> TestClient:
    app = create_app(
        pipeline_override=kwargs.pop("pipeline_override", _StubPipeline()),
        load_model_on_startup=False,
        internal_api_key=kwargs.pop("internal_api_key", TEST_API_KEY),  # type: ignore[arg-type]
        allow_insecure_no_auth=kwargs.pop("allow_insecure_no_auth", False),  # type: ignore[arg-type]
        enable_test_ui=kwargs.pop("enable_test_ui", False),  # type: ignore[arg-type]
        enable_docs=kwargs.pop("enable_docs", False),  # type: ignore[arg-type]
    )
    return TestClient(app)


def test_app_main_entrypoint_is_wired() -> None:
    assert entrypoint_app.title == "BrainMemo PhoBERT Moderation Service"


def test_health_and_ready_exempt_from_api_key() -> None:
    with _make_client() as client:
        health = client.get("/health")
        assert health.status_code == 200
        assert health.json()["status"] == "ok"
        assert health.json()["ready"] is True

        ready = client.get("/ready")
        assert ready.status_code == 200
        assert ready.json()["status"] == "ready"


def test_readiness_returns_503_when_model_not_loaded() -> None:
    with _make_client(pipeline_override=None) as client:
        health = client.get("/health")
        assert health.status_code == 200
        assert health.json()["ready"] is False

        ready = client.get("/ready")
        assert ready.status_code == 503

        headers = {"X-Internal-Api-Key": TEST_API_KEY}
        assert client.get("/v1/info", headers=headers).status_code == 503
        assert (
            client.post("/v1/moderate", headers=headers, json={"comment_id": "c1", "text": "xin chào"}).status_code
            == 503
        )
        assert client.post("/score", headers=headers, json={"text": "xin chào"}).status_code == 503


def test_api_key_authentication_enforced_on_all_internal_endpoints() -> None:
    with _make_client() as client:
        # Missing key -> 401
        assert client.get("/v1/info").status_code == 401
        assert client.post("/v1/moderate", json={"comment_id": "c1", "text": "hello"}).status_code == 401
        assert (
            client.post("/v1/moderate/batch", json={"comments": [{"comment_id": "c1", "text": "hello"}]}).status_code
            == 401
        )
        assert client.post("/score", json={"text": "hello"}).status_code == 401

        # Wrong key -> 401
        bad = {"X-Internal-Api-Key": "wrong-key"}
        assert client.get("/v1/info", headers=bad).status_code == 401
        assert client.post("/v1/moderate", headers=bad, json={"comment_id": "c1", "text": "hello"}).status_code == 401
        assert client.post("/score", headers=bad, json={"text": "hello"}).status_code == 401


def test_empty_api_key_fails_closed_by_default() -> None:
    with _make_client(internal_api_key="", allow_insecure_no_auth=False) as client:
        res = client.post("/v1/moderate", json={"comment_id": "c1", "text": "xin chào"})
        assert res.status_code == 503


def test_moderate_single_returns_full_schema_across_all_branches() -> None:
    headers = {"X-Internal-Api-Key": TEST_API_KEY}
    with _make_client() as client:
        # 1. Clean KEEP
        r_clean = client.post(
            "/v1/moderate",
            headers=headers,
            json={"comment_id": "c_clean", "text": "Bài viết rất hay!"},
        )
        assert r_clean.status_code == 200
        body = r_clean.json()
        assert REQUIRED_RESPONSE_FIELDS.issubset(body.keys())
        assert body["recommended_action"] == ModerationAction.KEEP.value
        assert body["predicted_label"] == "CLEAN"
        assert body["sentiment"] == "POSITIVE"

        # 2. Attitude / sarcasm REPORT_ADMIN
        r_att = client.post(
            "/v1/moderate",
            headers=headers,
            json={"comment_id": "c_att", "text": "dễ thế mà cũng kêu"},
        )
        assert r_att.status_code == 200
        att_body = r_att.json()
        assert REQUIRED_RESPONSE_FIELDS.issubset(att_body.keys())
        assert att_body["recommended_action"] == ModerationAction.REPORT_ADMIN.value
        assert att_body["trigger_layer"] == "attitude_detector"
        assert att_body["attitude_flag"] is True
        assert att_body["is_violation"] is True

        # 3. High-confidence / hard-block AUTO_HIDE_NO_ADMIN (advisory recommendation only)
        r_severe = client.post(
            "/v1/moderate",
            headers=headers,
            json={"comment_id": "c_severe", "text": "địt mẹ cút đi"},
        )
        assert r_severe.status_code == 200
        sev_body = r_severe.json()
        assert REQUIRED_RESPONSE_FIELDS.issubset(sev_body.keys())
        assert sev_body["recommended_action"] == ModerationAction.AUTO_HIDE_NO_ADMIN.value
        assert sev_body["trigger_layer"] == "rule_filter"


def test_moderate_batch_and_validation() -> None:
    headers = {"X-Internal-Api-Key": TEST_API_KEY}
    with _make_client() as client:
        ok = client.post(
            "/v1/moderate/batch",
            headers=headers,
            json={
                "comments": [
                    {"comment_id": "b1", "text": "cảm ơn bạn"},
                    {"comment_id": "b2", "text": "viết vkl quá"},
                    {"comment_id": "b3", "text": "dễ thế mà cũng kêu"},
                ]
            },
        )
        assert ok.status_code == 200
        items = ok.json()
        assert len(items) == 3
        assert [x["recommended_action"] for x in items] == ["KEEP", "REPORT_ADMIN", "REPORT_ADMIN"]

        # Empty batch rejected (422)
        assert client.post("/v1/moderate/batch", headers=headers, json={"comments": []}).status_code == 422

        # Over max batch size (> 128) rejected (422)
        too_many = [{"comment_id": f"id_{i}", "text": "ok"} for i in range(129)]
        assert client.post("/v1/moderate/batch", headers=headers, json={"comments": too_many}).status_code == 422

        # Whitespace-only text rejected (422)
        assert (
            client.post(
                "/v1/moderate/batch",
                headers=headers,
                json={"comments": [{"comment_id": "c1", "text": "   "}]},
            ).status_code
            == 422
        )


def test_legacy_score_endpoint_compatibility_and_full_fields() -> None:
    headers = {"X-Internal-Api-Key": TEST_API_KEY}
    with _make_client() as client:
        res = client.post("/score", headers=headers, json={"text": "dễ thế mà cũng kêu"})
        assert res.status_code == 200
        body = res.json()
        # Legacy IPhoBertClient fields
        assert "score" in body and 0.0 <= body["score"] <= 1.0
        assert body["flagged"] is True  # Branch B attitude violation must NOT be lost!
        assert body["label"] == "CLEAN"
        assert body["model"] == "phobert-v2-mod-0.3.1-dual-sarcasm"
        # Full PhoBERT fields preserved
        assert REQUIRED_RESPONSE_FIELDS.issubset(body.keys())
        assert body["recommended_action"] == "REPORT_ADMIN"
        assert body["trigger_layer"] == "attitude_detector"
        assert body["attitude_flag"] is True


def test_info_endpoint_returns_model_metadata() -> None:
    headers = {"X-Internal-Api-Key": TEST_API_KEY}
    with _make_client() as client:
        res = client.get("/v1/info", headers=headers)
        assert res.status_code == 200
        data = res.json()
        assert data["model_version"] == "phobert-v2-mod-0.3.1-dual-sarcasm"
        assert data["lexical_ensemble"] is True
        assert data["attitude_detector"] is True
        assert data["sarcasm_detector"] is True
        assert data["sentiment_enabled"] is True
        assert data["advisory_only"] is True


def test_enable_test_ui_and_enable_docs_flags() -> None:
    # Default production mode: UI, Swagger, ReDoc, and OpenAPI schema all disabled
    with _make_client(enable_test_ui=False, enable_docs=False) as prod_client:
        assert prod_client.get("/").status_code == 404
        assert prod_client.get("/docs").status_code == 404
        assert prod_client.get("/redoc").status_code == 404
        assert prod_client.get("/openapi.json").status_code == 404

    # Local dev opt-in mode: UI and Docs enabled
    with _make_client(enable_test_ui=True, enable_docs=True) as dev_client:
        ui = dev_client.get("/")
        assert ui.status_code == 200
        assert "PhoBERT Comment Moderation" in ui.text
        assert dev_client.get("/docs").status_code == 200
        assert dev_client.get("/openapi.json").status_code == 200
