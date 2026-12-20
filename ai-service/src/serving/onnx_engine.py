"""Layer 2: High-accuracy ONNX Runtime inference engine with Sliding Window, Vector Scaling,
and optional Multi-View Lexical Ensemble.

Loads a self-contained `model_bundle/` so production serving requires zero PyTorch.
"""

from __future__ import annotations

import json
import time
from pathlib import Path
from typing import Sequence

import numpy as np
import onnxruntime as ort
from transformers import AutoTokenizer

from src.preprocessing.pipeline import PhoBERTPreprocessor
from src.serving.decision_engine import ModerationDecisionEngine, ThresholdPolicy
from src.serving.rule_filter import FastRuleFilter
from src.serving.schemas import CommentInput, ModerationResult


def _softmax_calibrated(
    logits: np.ndarray,
    temperature: float,
    class_scales: Sequence[float] | None = None,
    class_biases: Sequence[float] | None = None,
) -> np.ndarray:
    adjusted = np.asarray(logits, dtype=np.float64)
    if class_scales is not None:
        adjusted = adjusted * np.asarray(class_scales, dtype=np.float64).reshape(1, -1)
    if class_biases is not None:
        adjusted = adjusted + np.asarray(class_biases, dtype=np.float64).reshape(1, -1)
    scaled = adjusted / max(float(temperature), 1e-4)
    shifted = scaled - np.max(scaled, axis=-1, keepdims=True)
    exp = np.exp(shifted)
    return exp / np.sum(exp, axis=-1, keepdims=True)


class PhoBERTModerationPipeline:
    def __init__(
        self,
        bundle_dir: str | Path,
        intra_op_threads: int = 2,
        use_gpu: bool = False,
    ) -> None:
        self.bundle_dir = Path(bundle_dir)
        meta = json.loads((self.bundle_dir / "model_meta.json").read_text(encoding="utf-8"))
        thresholds = json.loads((self.bundle_dir / "thresholds.json").read_text(encoding="utf-8"))

        self.label_names: list[str] = list(meta["label_names"])
        self.max_length: int = int(meta["max_length"])
        self.window_stride: int = max(32, self.max_length - 32)
        self.temperature: float = float(thresholds.get("temperature", 1.0))
        self.class_scales: list[float] | None = thresholds.get("class_scales")
        self.class_biases: list[float] | None = thresholds.get("class_biases")
        prior_offsets = thresholds.get("class_prior_offsets")

        self.preprocessor = PhoBERTPreprocessor.from_json(self.bundle_dir / "preprocess_config.json")
        self.rule_filter = FastRuleFilter(thresholds.get("hard_block_regexes", []), check_unaccented=False)
        self.decision_engine = ModerationDecisionEngine(
            ThresholdPolicy(
                model_version=str(thresholds.get("model_version", "phobert-v2-mod")),
                temperature=self.temperature,
                t_low=float(thresholds.get("t_low", 0.35)),
                t_high=float(thresholds.get("t_high", 0.95)),
                class_prior_offsets=tuple(float(x) for x in prior_offsets) if prior_offsets else None,
                t_attitude=(
                    float(thresholds["t_attitude"]) if thresholds.get("t_attitude") is not None else None
                ),
            )
        )

        self.tokenizer = AutoTokenizer.from_pretrained(str(self.bundle_dir / "tokenizer"))
        self.pad_token_id: int = int(self.tokenizer.pad_token_id if self.tokenizer.pad_token_id is not None else 1)

        # Optional lightweight multi-view TF-IDF auxiliary ensemble
        self.lexical_ensemble = None
        self.lexical_alpha: float = float(meta.get("lexical_ensemble_alpha", 0.0))
        lex_file = meta.get("lexical_ensemble_file")
        if lex_file and self.lexical_alpha > 0.0 and (self.bundle_dir / lex_file).exists():
            from src.training.lexical_aux import VietnameseLexicalEnsemble

            self.lexical_ensemble = VietnameseLexicalEnsemble.load(self.bundle_dir / lex_file)

        opts = ort.SessionOptions()
        opts.intra_op_num_threads = intra_op_threads
        opts.inter_op_num_threads = 1
        opts.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
        opts.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL

        providers = ["CUDAExecutionProvider", "CPUExecutionProvider"] if use_gpu else ["CPUExecutionProvider"]
        onnx_path = self.bundle_dir / meta["onnx_file"]
        self.session = ort.InferenceSession(str(onnx_path), sess_options=opts, providers=providers)

        # Optional Branch B: Vietnamese Sentiment ONNX + ViCTSD Veiled Toxicity & Attitude Detector
        self.sentiment_session = None
        self.sentiment_tokenizer = None
        self.sentiment_labels: list[str] = list(meta.get("sentiment_labels", ["NEGATIVE", "POSITIVE", "NEUTRAL"]))
        self.attitude_detector = None
        sent_file = meta.get("sentiment_onnx_file")
        sent_tok_dir = meta.get("sentiment_tokenizer_dir")
        if sent_file and (self.bundle_dir / sent_file).exists():
            self.sentiment_session = ort.InferenceSession(
                str(self.bundle_dir / sent_file), sess_options=opts, providers=providers
            )
            tok_path = self.bundle_dir / sent_tok_dir if sent_tok_dir else self.bundle_dir / "tokenizer"
            self.sentiment_tokenizer = AutoTokenizer.from_pretrained(str(tok_path))
        att_file = meta.get("attitude_detector_file")
        if att_file and (self.bundle_dir / att_file).exists():
            from src.training.attitude_detector import VietnameseAttitudeDetector

            self.attitude_detector = VietnameseAttitudeDetector.load(self.bundle_dir / att_file)

        self.sarcasm_detector = None
        sarc_file = meta.get("sarcasm_detector_file")
        if sarc_file and (self.bundle_dir / sarc_file).exists():
            from src.serving.sarcasm_detector import VietnameseSarcasmDetector

            self.sarcasm_detector = VietnameseSarcasmDetector.load(self.bundle_dir / sarc_file)

    def _build_sliding_windows(self, segmented_texts: Sequence[str]) -> tuple[np.ndarray, np.ndarray, list[int]]:
        """Tokenize texts; split any comment > max_length into overlapping windows so tail profanity is caught."""
        window_ids: list[list[int]] = []
        owner_indices: list[int] = []
        inner_max = self.max_length - 2

        for idx, text in enumerate(segmented_texts):
            full_ids = self.tokenizer.encode(text, add_special_tokens=True, truncation=False)
            if len(full_ids) <= self.max_length:
                window_ids.append(full_ids)
                owner_indices.append(idx)
            else:
                bos_id, eos_id = full_ids[0], full_ids[-1]
                body = full_ids[1:-1]
                start = 0
                while start < len(body):
                    chunk = body[start : start + inner_max]
                    window_ids.append([bos_id] + chunk + [eos_id])
                    owner_indices.append(idx)
                    if start + inner_max >= len(body):
                        break
                    start += self.window_stride

        max_len_batch = max(len(seq) for seq in window_ids)
        input_ids = np.full((len(window_ids), max_len_batch), self.pad_token_id, dtype=np.int64)
        attention_mask = np.zeros((len(window_ids), max_len_batch), dtype=np.int64)
        for row_idx, seq in enumerate(window_ids):
            seq_len = len(seq)
            input_ids[row_idx, :seq_len] = seq
            attention_mask[row_idx, :seq_len] = 1
        return input_ids, attention_mask, owner_indices

    def predict_batch(self, items: Sequence[CommentInput]) -> list[ModerationResult]:
        if not items:
            return []

        start = time.perf_counter()
        results: list[ModerationResult | None] = [None] * len(items)
        ai_indices: list[int] = []
        normalized_texts: list[str] = []
        segmented_texts: list[str] = []

        # Layer 1: Normalize + check hard-block profanity first
        for idx, item in enumerate(items):
            normalized = self.preprocessor.normalizer.normalize(item.text)
            hard_match = self.rule_filter.match_hard_block(normalized)
            if hard_match is not None:
                elapsed_ms = (time.perf_counter() - start) * 1000.0
                probs = {lbl: (1.0 if i == len(self.label_names) - 1 else 0.0) for i, lbl in enumerate(self.label_names)}
                results[idx] = self.decision_engine.decide(
                    comment_id=item.comment_id,
                    violation_score=1.0,
                    calibrated_probs=probs,
                    latency_ms=elapsed_ms,
                    trigger_layer="rule_filter",
                    hard_match=hard_match,
                    sentiment="NEGATIVE" if self.sentiment_session is not None else None,
                    negative_score=1.0 if self.sentiment_session is not None else None,
                )
            else:
                ai_indices.append(idx)
                normalized_texts.append(normalized)
                segmented_texts.append(self.preprocessor.segmenter.segment(normalized))

        # Layer 2: Batched ONNX PhoBERT (+ Sliding Window + Optional Lexical Ensemble)
        if ai_indices:
            input_ids, attention_mask, owner_indices = self._build_sliding_windows(segmented_texts)
            win_logits = self.session.run(
                None,
                {"input_ids": input_ids, "attention_mask": attention_mask},
            )[0]
            win_probs = _softmax_calibrated(
                win_logits,
                temperature=self.temperature,
                class_scales=self.class_scales,
                class_biases=self.class_biases,
            )

            # Max-Prob Pooling across windows belonging to the same long comment
            n_ai = len(ai_indices)
            phobert_probs = np.zeros((n_ai, len(self.label_names)), dtype=np.float64)
            best_vscore = np.full(n_ai, -1.0, dtype=np.float64)
            for win_idx, owner in enumerate(owner_indices):
                row_p = win_probs[win_idx]
                vscore = float(1.0 - row_p[0])
                if vscore > best_vscore[owner]:
                    best_vscore[owner] = vscore
                    phobert_probs[owner] = row_p

            trigger_layer = "phobert_onnx"
            probs_batch = phobert_probs
            if self.lexical_ensemble is not None and self.lexical_alpha > 0.0:
                lex_probs = self.lexical_ensemble.predict_calibrated_probs(normalized_texts)
                alpha = self.lexical_alpha
                probs_batch = (1.0 - alpha) * phobert_probs + alpha * lex_probs
                probs_batch = probs_batch / np.clip(probs_batch.sum(axis=-1, keepdims=True), 1e-9, None)
                trigger_layer = "phobert_onnx+lexical_ensemble"

            # Branch B: Optional Vietnamese Sentiment ONNX + ViCTSD Veiled Toxicity & Attitude Detector
            sent_probs_batch: np.ndarray | None = None
            tox_att_batch: np.ndarray | None = None
            con_batch: np.ndarray | None = None
            if self.sentiment_session is not None and self.sentiment_tokenizer is not None:
                s_enc = self.sentiment_tokenizer(
                    segmented_texts,
                    max_length=self.max_length,
                    padding=True,
                    truncation=True,
                    return_tensors="np",
                )
                s_logits = self.sentiment_session.run(
                    None,
                    {
                        "input_ids": s_enc["input_ids"].astype(np.int64),
                        "attention_mask": s_enc["attention_mask"].astype(np.int64),
                    },
                )[0]
                sent_probs_batch = _softmax_calibrated(s_logits, temperature=1.0)
                if self.attitude_detector is not None:
                    tox_att_batch, con_batch = self.attitude_detector.predict(
                        normalized_texts, probs_batch, sent_probs_batch
                    )
                if self.sarcasm_detector is not None:
                    neg_idx = self.sentiment_labels.index("NEGATIVE") if "NEGATIVE" in self.sentiment_labels else 0
                    pos_idx = self.sentiment_labels.index("POSITIVE") if "POSITIVE" in self.sentiment_labels else 1
                    neg_arr = sent_probs_batch[:, neg_idx]
                    pos_arr = sent_probs_batch[:, pos_idx]
                    sarc_scores, _ = self.sarcasm_detector.score_batch(
                        normalized_texts,
                        negative_scores=neg_arr,
                        constructive_scores=con_batch,
                        positive_scores=pos_arr,
                    )
                    if tox_att_batch is not None:
                        tox_att_batch = np.maximum(tox_att_batch, sarc_scores)
                    else:
                        tox_att_batch = sarc_scores

            total_ms = (time.perf_counter() - start) * 1000.0
            per_item_ms = total_ms / len(items)

            for batch_pos, orig_idx in enumerate(ai_indices):
                row_probs = probs_batch[batch_pos]
                prob_map = {lbl: float(row_probs[i]) for i, lbl in enumerate(self.label_names)}
                violation_score = float(1.0 - row_probs[0])

                sent_label = None
                neg_score = None
                sent_map = None
                if sent_probs_batch is not None:
                    s_row = sent_probs_batch[batch_pos]
                    sent_map = {lbl: float(s_row[i]) for i, lbl in enumerate(self.sentiment_labels)}
                    sent_label = max(sent_map, key=sent_map.get)
                    neg_score = float(sent_map.get("NEGATIVE", s_row[0]))

                results[orig_idx] = self.decision_engine.decide(
                    comment_id=items[orig_idx].comment_id,
                    violation_score=violation_score,
                    calibrated_probs=prob_map,
                    latency_ms=per_item_ms,
                    trigger_layer=trigger_layer,
                    sentiment=sent_label,
                    negative_score=neg_score,
                    sentiment_probs=sent_map,
                    toxic_attitude_score=float(tox_att_batch[batch_pos]) if tox_att_batch is not None else None,
                    constructive_score=float(con_batch[batch_pos]) if con_batch is not None else None,
                )

        return [r for r in results if r is not None]
