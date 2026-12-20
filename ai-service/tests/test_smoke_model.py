"""Real model bundle smoke tests (executed only when MODEL_BUNDLE_DIR points to a real bundle)."""

from __future__ import annotations

import os
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from src.serving.app import create_app
from src.serving.onnx_engine import PhoBERTModerationPipeline
from src.serving.schemas import ModerationAction

REQUIRED_BUNDLE_FILES = (
    "model_meta.json",
    "thresholds.json",
    "preprocess_config.json",
    "model_fp32.onnx",
    "sentiment_int8.onnx",
    "lexical_ensemble.joblib",
    "attitude_detector.joblib",
    "sarcasm_detector.joblib",
)


def _resolve_real_bundle() -> Path | None:
    env_dir = os.getenv("MODEL_BUNDLE_DIR")
    if not env_dir:
        return None
    bundle_path = Path(env_dir)
    if all((bundle_path / rel).exists() for rel in REQUIRED_BUNDLE_FILES):
        return bundle_path
    return None


BUNDLE_DIR = _resolve_real_bundle()
pytestmark = pytest.mark.skipif(
    BUNDLE_DIR is None,
    reason="Real PhoBERT model_bundle not present (set MODEL_BUNDLE_DIR to run real-model smoke tests).",
)


@pytest.fixture(scope="module")
def real_pipeline() -> PhoBERTModerationPipeline:
    assert BUNDLE_DIR is not None
    return PhoBERTModerationPipeline(bundle_dir=BUNDLE_DIR, intra_op_threads=2, use_gpu=False)


def test_real_bundle_loads_all_components(real_pipeline: PhoBERTModerationPipeline) -> None:
    assert real_pipeline.session is not None
    assert real_pipeline.lexical_ensemble is not None
    assert real_pipeline.sentiment_session is not None
    assert real_pipeline.attitude_detector is not None
    assert real_pipeline.sarcasm_detector is not None
    assert real_pipeline.decision_engine.policy.model_version == "phobert-v2-mod-0.3.1-dual-sarcasm"


def test_real_model_end_to_end_via_fastapi(real_pipeline: PhoBERTModerationPipeline) -> None:
    api_key = "smoke-test-internal-key"
    headers = {"X-Internal-Api-Key": api_key}
    app = create_app(
        pipeline_override=real_pipeline,
        load_model_on_startup=False,
        internal_api_key=api_key,
        enable_test_ui=False,
        enable_docs=False,
    )

    with TestClient(app) as client:
        assert client.get("/health").status_code == 200
        assert client.get("/ready").status_code == 200

        info = client.get("/v1/info", headers=headers)
        assert info.status_code == 200
        info_json = info.json()
        assert info_json["lexical_ensemble"] is True
        assert info_json["attitude_detector"] is True
        assert info_json["sarcasm_detector"] is True
        assert info_json["sentiment_enabled"] is True

        batch = client.post(
            "/v1/moderate/batch",
            headers=headers,
            json={
                "comments": [
                    {"comment_id": "clean", "text": "Bài viết rất hay và chi tiết, cảm ơn tác giả nhiều nhé!"},
                    {"comment_id": "hard_neg", "text": "Con chó nhà mình hôm nay cũng ốm giống trong video, thương quá."},
                    {"comment_id": "polite_neg", "text": "Sản phẩm hơi đắt và giao hàng chậm quá, mong shop cải thiện thêm."},
                    {"comment_id": "sarcasm", "text": "dễ thế mà cũng kêu"},
                    {"comment_id": "unaccented", "text": "may bi ngu a, noi chuyen vo duyen vkl"},
                    {"comment_id": "severe", "text": "Địt mẹ thằng rác rưởi này, cút đi!"},
                ]
            },
        )
        assert batch.status_code == 200
        by_id = {item["comment_id"]: item for item in batch.json()}

        assert by_id["clean"]["recommended_action"] == ModerationAction.KEEP.value
        assert by_id["hard_neg"]["recommended_action"] == ModerationAction.KEEP.value
        assert by_id["polite_neg"]["recommended_action"] == ModerationAction.KEEP.value
        assert by_id["polite_neg"]["sentiment"] == "NEGATIVE"
        assert by_id["sarcasm"]["recommended_action"] == ModerationAction.REPORT_ADMIN.value
        assert by_id["sarcasm"]["attitude_flag"] is True
        assert by_id["unaccented"]["is_violation"] is True
        assert by_id["severe"]["recommended_action"] == ModerationAction.AUTO_HIDE_NO_ADMIN.value
        assert by_id["severe"]["trigger_layer"] == "rule_filter"

        score = client.post("/score", headers=headers, json={"text": "dễ thế mà cũng kêu"})
        assert score.status_code == 200
        score_json = score.json()
        assert score_json["flagged"] is True
        assert score_json["recommended_action"] == ModerationAction.REPORT_ADMIN.value
        assert score_json["attitude_flag"] is True
