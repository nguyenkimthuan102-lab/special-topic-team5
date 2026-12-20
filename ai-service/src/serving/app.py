"""Production FastAPI service exposing PhoBERT moderation endpoints with internal API key auth.

Endpoints:
- GET  /health            (liveness probe, exempt from API key)
- GET  /ready             (readiness probe, exempt from API key)
- GET  /v1/info           (model & policy metadata, requires X-Internal-Api-Key)
- POST /v1/moderate       (single comment moderation, requires X-Internal-Api-Key)
- POST /v1/moderate/batch (batch comment moderation, requires X-Internal-Api-Key)
- POST /score             (legacy BrainMemo /score compatibility, requires X-Internal-Api-Key)
- GET  /                  (optional test playground, enabled only when ENABLE_TEST_UI=true)

Business rule:
- AI Service is purely advisory and stateless. Even when the model recommends
  `AUTO_HIDE_NO_ADMIN`, this service NEVER hides or deletes comments.
"""

from __future__ import annotations

import asyncio
import hmac
import logging
import os
from contextlib import asynccontextmanager
from typing import Any
from uuid import uuid4

from fastapi import Depends, FastAPI, Header, HTTPException, status
from fastapi.responses import HTMLResponse

from src.serving.onnx_engine import PhoBERTModerationPipeline
from src.serving.schemas import (
    BatchModerationRequest,
    CommentInput,
    ModerationResult,
    ScoreRequest,
    ScoreResponse,
)

logger = logging.getLogger(__name__)

TEST_UI_HTML = """<!DOCTYPE html>
<html lang="vi">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>PhoBERT Comment Moderation — Test Playground</title>
  <style>
    :root { --bg:#0f172a; --card:#1e293b; --muted:#94a3b8; --text:#f8fafc; --border:#334155; --green:#10b981; --amber:#f59e0b; --red:#ef4444; --blue:#3b82f6; }
    * { box-sizing: border-box; font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif; }
    body { margin: 0; background: var(--bg); color: var(--text); padding: 24px; }
    .wrap { max-width: 920px; margin: 0 auto; }
    h1 { margin: 0 0 6px; font-size: 24px; }
    .sub { color: var(--muted); font-size: 14px; margin-bottom: 20px; }
    .card { background: var(--card); border: 1px solid var(--border); border-radius: 14px; padding: 20px; margin-bottom: 18px; }
    textarea, input[type="password"] { width: 100%; background: #0b1220; color: var(--text); border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px; font-size: 14px; }
    textarea { min-height: 100px; font-size: 15px; resize: vertical; }
    textarea:focus, input[type="password"]:focus { outline: none; border-color: var(--blue); }
    .row { display: flex; gap: 10px; flex-wrap: wrap; align-items: center; margin-top: 12px; }
    button { background: var(--blue); color: #fff; border: none; border-radius: 8px; padding: 10px 18px; font-weight: 600; cursor: pointer; font-size: 14px; }
    button:hover { opacity: 0.92; }
    button.sec { background: #334155; font-weight: 500; padding: 7px 12px; font-size: 13px; }
    button:disabled { opacity: 0.5; cursor: wait; }
    .presets { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 10px; }
    .badge { display: inline-block; padding: 4px 10px; border-radius: 999px; font-size: 12px; font-weight: 700; letter-spacing: 0.3px; }
    .KEEP { background: rgba(16,185,129,.18); color: #34d399; border: 1px solid rgba(16,185,129,.4); }
    .REPORT_ADMIN { background: rgba(245,158,11,.18); color: #fbbf24; border: 1px solid rgba(245,158,11,.4); }
    .AUTO_HIDE_NO_ADMIN { background: rgba(239,68,68,.18); color: #f87171; border: 1px solid rgba(239,68,68,.4); }
    .sent-NEGATIVE { background: rgba(244,63,94,.16); color: #fda4af; border: 1px solid rgba(244,63,94,.35); }
    .sent-NEUTRAL { background: rgba(148,163,184,.16); color: #cbd5e1; border: 1px solid rgba(148,163,184,.35); }
    .sent-POSITIVE { background: rgba(34,197,94,.16); color: #86efac; border: 1px solid rgba(34,197,94,.35); }
    .res-item { border: 1px solid var(--border); background: #0b1220; border-radius: 10px; padding: 14px; margin-top: 12px; }
    .res-top { display: flex; justify-content: space-between; align-items: center; gap: 10px; flex-wrap: wrap; }
    .bar-bg { width: 100%; height: 10px; background: #1e293b; border-radius: 999px; overflow: hidden; margin: 10px 0 6px; position: relative; }
    .bar-fill { height: 100%; transition: width .25s ease; }
    .meta { font-size: 13px; color: var(--muted); display: flex; gap: 16px; flex-wrap: wrap; margin-top: 6px; }
    .probs { display: flex; gap: 14px; font-size: 13px; margin-top: 6px; }
    .txt-preview { font-size: 15px; margin: 6px 0; white-space: pre-wrap; }
    .pill { font-size: 12px; color: var(--muted); background: #0b1220; border: 1px solid var(--border); padding: 4px 10px; border-radius: 8px; }
    a { color: #60a5fa; text-decoration: none; }
  </style>
</head>
<body>
  <div class="wrap">
    <h1>PhoBERT Comment Moderation — Test Playground</h1>
    <div class="sub">
      Model: <span id="modelVer">loading...</span> ·
      Ngưỡng: <span id="thresholds">...</span>
    </div>

    <div class="card">
      <label for="apiKeyInput" style="font-size:13px;color:var(--muted);display:block;margin-bottom:6px;">
        X-Internal-Api-Key (nếu service bật xác thực):
      </label>
      <div class="row" style="margin-top:0;margin-bottom:14px;">
        <input id="apiKeyInput" type="password" placeholder="Nhập X-Internal-Api-Key..." style="flex:1;min-width:220px;" />
        <button class="sec" onclick="loadInfo()">Tải thông tin model</button>
      </div>
      <label for="inputText" style="font-size:14px;color:var(--muted);display:block;margin-bottom:8px;">
        Nhập bình luận cần kiểm duyệt (mỗi dòng 1 bình luận để test hàng loạt):
      </label>
      <textarea id="inputText" placeholder="Nhập bình luận tiếng Việt tại đây... (Ctrl+Enter để chạy)"></textarea>
      <div class="row">
        <button id="runBtn" onclick="runCheck()">Kiểm duyệt ngay</button>
        <button class="sec" onclick="clearAll()">Xóa</button>
        <span class="pill" id="statusPill">Sẵn sàng</span>
      </div>
      <div style="font-size:12px;color:var(--muted);margin-top:14px;">Mẫu test nhanh:</div>
      <div class="presets">
        <button class="sec" onclick="setSample('Bài viết rất hay và chi tiết, cảm ơn tác giả nhiều nhé!')">Bình luận tích cực</button>
        <button class="sec" onclick="setSample('Con chó nhà mình hôm nay cũng ốm giống trong video, thương quá.')">Hard Negative (chó)</button>
        <button class="sec" onclick="setSample('Sản phẩm hơi đắt và giao hàng chậm quá, mong shop cải thiện thêm.')">Góp ý tiêu cực văn minh</button>
        <button class="sec" onclick="setSample('dễ thế mà cũng kêu')">Mỉa mai ngắn (cà khịa)</button>
        <button class="sec" onclick="setSample('Trình độ kiểu này chắc cháu tiểu học cũng làm được, đúng là vô dụng mà cứ thích lên mặt.')">Tiêu cực / công kích ngầm</button>
        <button class="sec" onclick="setSample('Làm ăn như cc vậy, chờ cả tuần không thấy giao hàng.')">Tục tĩu nhẹ</button>
        <button class="sec" onclick="setSample('may bi ngu a, noi chuyen vo duyen vkl')">Không dấu</button>
        <button class="sec" onclick="setSample('Mày là đồ óc chó vô học, cút khỏi diễn đàn đi 🖕')">Công kích nặng</button>
      </div>
    </div>

    <div class="card" id="resultsCard" style="display:none;">
      <div style="font-weight:700;font-size:16px;">Kết quả phân tích (Advisory only)</div>
      <div id="resultsList"></div>
    </div>
  </div>

  <script>
    function authHeaders() {
      const h = { 'Content-Type': 'application/json' };
      const k = document.getElementById('apiKeyInput').value.trim();
      if (k) h['X-Internal-Api-Key'] = k;
      return h;
    }
    async function loadInfo() {
      try {
        const res = await fetch('/v1/info', { headers: authHeaders() });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const info = await res.json();
        const extras = [info.lexical_ensemble ? 'Lexical' : null, info.attitude_detector ? 'Sentiment+ViCTSD Attitude' : null, info.sarcasm_detector ? 'Sarcasm' : null].filter(Boolean).join(' + ');
        document.getElementById('modelVer').textContent = info.model_version + ' (' + info.onnx_file + (extras ? ' + ' + extras : '') + ')';
        const attTxt = info.t_attitude != null ? ` | ATTITUDE_TOXIC >= ${info.t_attitude}` : '';
        document.getElementById('thresholds').textContent = `KEEP < ${info.t_low} | REPORT_ADMIN [${info.t_low}, ${info.t_high}) | AUTO_HIDE >= ${info.t_high}${attTxt}`;
      } catch (e) {
        document.getElementById('modelVer').textContent = 'auth required / not ready (' + e.message + ')';
      }
    }
    loadInfo();

    function setSample(txt) {
      document.getElementById('inputText').value = txt;
      runCheck();
    }
    function clearAll() {
      document.getElementById('inputText').value = '';
      document.getElementById('resultsCard').style.display = 'none';
      document.getElementById('resultsList').innerHTML = '';
    }
    document.getElementById('inputText').addEventListener('keydown', (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') runCheck();
    });

    function esc(s) {
      return String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
    }

    async function runCheck() {
      const raw = document.getElementById('inputText').value.trim();
      if (!raw) return;
      const lines = raw.split(/\\r?\\n/).map(s => s.trim()).filter(Boolean);
      const btn = document.getElementById('runBtn');
      const pill = document.getElementById('statusPill');
      btn.disabled = true;
      pill.textContent = `Đang quét ${lines.length} bình luận...`;

      try {
        const comments = lines.map((text, i) => ({ comment_id: 'test_' + (i + 1), text }));
        const res = await fetch('/v1/moderate/batch', {
          method: 'POST',
          headers: authHeaders(),
          body: JSON.stringify({ comments })
        });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const data = await res.json();
        renderResults(lines, data);
        pill.textContent = `Xong (${data.length} bình luận)`;
      } catch (err) {
        pill.textContent = 'Lỗi: ' + err.message;
      } finally {
        btn.disabled = false;
      }
    }

    function renderResults(lines, items) {
      const card = document.getElementById('resultsCard');
      const list = document.getElementById('resultsList');
      card.style.display = 'block';
      list.innerHTML = items.map((r, i) => {
        const pct = Math.round(r.violation_score * 1000) / 10;
        const action = r.recommended_action || r.action;
        const color = action === 'KEEP' ? '#10b981' : (action === 'REPORT_ADMIN' ? '#f59e0b' : '#ef4444');
        const sentBadge = r.sentiment ? `<span class="badge sent-${r.sentiment}">${esc(r.sentiment)}${r.negative_score != null ? ' · Neg ' + (r.negative_score * 100).toFixed(0) + '%' : ''}</span>` : '';
        const attInfo = r.toxic_attitude_score != null
          ? `<div class="probs"><span>Thái độ độc hại/mỉa mai: <b>${(r.toxic_attitude_score * 100).toFixed(1)}%</b>${r.attitude_flag ? ' [FLAG]' : ''}</span>`
            + (r.constructive_score != null ? `<span>Tính xây dựng: <b>${(r.constructive_score * 100).toFixed(1)}%</b></span>` : '')
            + `</div>`
          : '';
        return `
          <div class="res-item">
            <div class="res-top">
              <div style="display:flex;gap:8px;flex-wrap:wrap;align-items:center;">
                <span class="badge ${esc(action)}">${esc(action)}</span>
                ${sentBadge}
              </div>
              <span style="font-weight:700;color:${color}">Violation Score: ${pct}%</span>
            </div>
            <div class="txt-preview">${esc(lines[i] || '')}</div>
            <div class="bar-bg"><div class="bar-fill" style="width:${pct}%;background:${color};"></div></div>
            <div class="probs">
              <span>CLEAN: <b>${((r.calibrated_probs.CLEAN || 0) * 100).toFixed(1)}%</b></span>
              <span>OFFENSIVE: <b>${((r.calibrated_probs.OFFENSIVE || 0) * 100).toFixed(1)}%</b></span>
              <span>HATE: <b>${((r.calibrated_probs.HATE || 0) * 100).toFixed(1)}%</b></span>
            </div>
            ${attInfo}
            <div class="meta">
              <span>Nhãn: <b>${esc(r.predicted_label)}</b></span>
              <span>Đề xuất: <b>${esc(action)}</b></span>
              <span>Tầng: <b>${esc(r.trigger_layer)}</b></span>
              <span>Độ trễ: <b>${r.latency_ms} ms</b></span>
            </div>
            <div style="font-size:12px;color:var(--muted);margin-top:6px;">Lý do: ${esc(r.reason)}</div>
          </div>`;
      }).join('');
    }
  </script>
</body>
</html>
"""


def _parse_bool_env(name: str, default: bool = False) -> bool:
    raw = os.getenv(name)
    if raw is None:
        return default
    return raw.strip().lower() in {"1", "true", "yes", "on"}


def create_app(
    *,
    pipeline_override: Any | None = None,
    load_model_on_startup: bool = True,
    internal_api_key: str | None = None,
    allow_insecure_no_auth: bool | None = None,
    enable_test_ui: bool | None = None,
    enable_docs: bool | None = None,
    model_bundle_dir: str | None = None,
) -> FastAPI:
    """Build a configured FastAPI instance for production serving or isolated tests."""
    docs_enabled = _parse_bool_env("ENABLE_DOCS", False) if enable_docs is None else enable_docs
    ui_enabled = _parse_bool_env("ENABLE_TEST_UI", False) if enable_test_ui is None else enable_test_ui
    resolved_api_key = os.getenv("INTERNAL_API_KEY", "") if internal_api_key is None else internal_api_key
    resolved_allow_no_auth = (
        _parse_bool_env("ALLOW_INSECURE_NO_AUTH", False)
        if allow_insecure_no_auth is None
        else allow_insecure_no_auth
    )

    state: dict[str, Any] = {
        "pipeline": pipeline_override,
        "load_error": None,
    }

    @asynccontextmanager
    async def lifespan(_app: FastAPI):
        if state["pipeline"] is None and load_model_on_startup:
            bundle_dir = model_bundle_dir or os.getenv("MODEL_BUNDLE_DIR", "/app/models/model_bundle")
            threads = int(os.getenv("ORT_INTRA_OP_THREADS", "2"))
            use_gpu = _parse_bool_env("USE_GPU", False)
            try:
                state["pipeline"] = PhoBERTModerationPipeline(
                    bundle_dir=bundle_dir,
                    intra_op_threads=threads,
                    use_gpu=use_gpu,
                )
                state["load_error"] = None
                logger.info(
                    "Loaded PhoBERT moderation bundle from %s (version=%s)",
                    bundle_dir,
                    state["pipeline"].decision_engine.policy.model_version,
                )
            except Exception as exc:  # pragma: no cover - verified via readiness tests
                state["pipeline"] = None
                state["load_error"] = str(exc)
                logger.exception("Failed to load PhoBERT model bundle from %s", bundle_dir)
        yield
        if pipeline_override is None:
            state["pipeline"] = None

    def verify_internal_api_key(
        x_internal_api_key: str | None = Header(default=None, alias="X-Internal-Api-Key"),
    ) -> None:
        expected = resolved_api_key
        if not expected:
            if resolved_allow_no_auth:
                return
            raise HTTPException(
                status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
                detail="Internal API key authentication is not configured.",
            )
        if not x_internal_api_key or not hmac.compare_digest(
            x_internal_api_key.encode("utf-8"),
            expected.encode("utf-8"),
        ):
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Invalid or missing internal API key.",
            )

    def _require_pipeline() -> Any:
        pipeline = state.get("pipeline")
        if pipeline is None:
            raise HTTPException(
                status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
                detail="Model bundle not loaded yet.",
            )
        return pipeline

    app_instance = FastAPI(
        title="BrainMemo PhoBERT Moderation Service",
        version="0.3.1",
        description=(
            "Internal Vietnamese comment moderation AI service powered by PhoBERT ONNX, "
            "Multi-View Lexical Ensemble, Sentiment ONNX, Attitude Detector, and Sarcasm Detector. "
            "Advisory only: never auto-deletes or auto-hides comments."
        ),
        lifespan=lifespan,
        docs_url="/docs" if docs_enabled else None,
        redoc_url="/redoc" if docs_enabled else None,
        openapi_url="/openapi.json" if docs_enabled else None,
    )
    app_instance.state.moderation_state = state

    if ui_enabled:

        @app_instance.get("/", response_class=HTMLResponse, include_in_schema=False)
        async def test_ui() -> HTMLResponse:
            return HTMLResponse(content=TEST_UI_HTML)

    @app_instance.get("/health")
    async def health() -> dict[str, Any]:
        pipeline = state.get("pipeline")
        return {
            "status": "ok",
            "ready": pipeline is not None,
            "model_version": pipeline.decision_engine.policy.model_version if pipeline is not None else None,
        }

    @app_instance.get("/ready")
    async def ready() -> dict[str, Any]:
        pipeline = state.get("pipeline")
        if pipeline is None:
            raise HTTPException(
                status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
                detail="Model bundle not loaded yet.",
            )
        return {
            "status": "ready",
            "model_version": pipeline.decision_engine.policy.model_version,
        }

    @app_instance.get("/v1/info", dependencies=[Depends(verify_internal_api_key)])
    async def info() -> dict[str, Any]:
        pipeline = _require_pipeline()
        bundle_dir = getattr(pipeline, "bundle_dir", None)
        if bundle_dir is not None and (bundle_dir / "model_fp32.onnx").exists():
            onnx_file = "model_fp32.onnx"
        else:
            onnx_file = "model_int8.onnx"
        return {
            "model_version": pipeline.decision_engine.policy.model_version,
            "onnx_file": onnx_file,
            "lexical_ensemble": pipeline.lexical_ensemble is not None,
            "lexical_alpha": pipeline.lexical_alpha,
            "attitude_detector": pipeline.attitude_detector is not None,
            "sarcasm_detector": getattr(pipeline, "sarcasm_detector", None) is not None,
            "sentiment_enabled": pipeline.sentiment_session is not None,
            "t_low": pipeline.decision_engine.policy.t_low,
            "t_high": pipeline.decision_engine.policy.t_high,
            "t_attitude": pipeline.decision_engine.policy.t_attitude,
            "advisory_only": True,
        }

    @app_instance.post(
        "/v1/moderate",
        response_model=ModerationResult,
        dependencies=[Depends(verify_internal_api_key)],
    )
    async def moderate_single(payload: CommentInput) -> ModerationResult:
        pipeline = _require_pipeline()
        loop = asyncio.get_running_loop()
        results = await loop.run_in_executor(None, pipeline.predict_batch, [payload])
        return results[0]

    @app_instance.post(
        "/v1/moderate/batch",
        response_model=list[ModerationResult],
        dependencies=[Depends(verify_internal_api_key)],
    )
    async def moderate_batch(payload: BatchModerationRequest) -> list[ModerationResult]:
        pipeline = _require_pipeline()
        loop = asyncio.get_running_loop()
        return await loop.run_in_executor(None, pipeline.predict_batch, payload.comments)

    @app_instance.post(
        "/score",
        response_model=ScoreResponse,
        dependencies=[Depends(verify_internal_api_key)],
    )
    async def score_legacy(payload: ScoreRequest) -> ScoreResponse:
        pipeline = _require_pipeline()
        item = CommentInput(
            comment_id=payload.comment_id or f"score-{uuid4().hex}",
            text=payload.text,
        )
        loop = asyncio.get_running_loop()
        results = await loop.run_in_executor(None, pipeline.predict_batch, [item])
        return ScoreResponse.from_moderation_result(results[0])

    return app_instance


app = create_app()
