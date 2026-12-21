"""Temperature / Vector scaling calibration and 3-tier threshold tuning.

Routing policy:
- score < t_low            -> KEEP
- t_low <= score < t_high  -> REPORT_ADMIN (gray zone sent to admin queue)
- score >= t_high          -> AUTO_HIDE_NO_ADMIN (high-confidence violation hidden automatically)
"""

from __future__ import annotations

from typing import Sequence

import numpy as np


def apply_logit_calibration(
    logits: np.ndarray,
    temperature: float = 1.0,
    class_scales: Sequence[float] | None = None,
    class_biases: Sequence[float] | None = None,
) -> np.ndarray:
    """Apply optional vector scaling `(logits * scale + bias) / temperature`."""
    adjusted = np.asarray(logits, dtype=np.float64)
    if class_scales is not None:
        scales = np.asarray(class_scales, dtype=np.float64).reshape(1, -1)
        adjusted = adjusted * scales
    if class_biases is not None:
        biases = np.asarray(class_biases, dtype=np.float64).reshape(1, -1)
        adjusted = adjusted + biases
    return adjusted / max(float(temperature), 1e-4)


def logits_to_violation_probs(
    logits: np.ndarray,
    temperature: float = 1.0,
    class_scales: Sequence[float] | None = None,
    class_biases: Sequence[float] | None = None,
) -> tuple[np.ndarray, np.ndarray]:
    """Return `(class_probs, violation_probs)` from raw logits."""
    scaled = apply_logit_calibration(
        logits,
        temperature=temperature,
        class_scales=class_scales,
        class_biases=class_biases,
    )
    shifted = scaled - np.max(scaled, axis=-1, keepdims=True)
    exp = np.exp(shifted)
    probs = exp / np.sum(exp, axis=-1, keepdims=True)
    # Class 0 is CLEAN; classes >= 1 (OFFENSIVE, HATE, or VIOLATION) represent violation
    violation_probs = 1.0 - probs[:, 0]
    return probs, violation_probs


def fit_temperature(val_logits: np.ndarray, val_labels: np.ndarray) -> float:
    """Optimize scalar temperature T > 0 on validation logits by minimizing NLL."""
    import torch
    import torch.nn as nn

    logits_t = torch.tensor(val_logits, dtype=torch.float32)
    labels_t = torch.tensor(val_labels, dtype=torch.long)
    log_temp = nn.Parameter(torch.zeros(1))
    criterion = nn.CrossEntropyLoss()
    optimizer = torch.optim.LBFGS([log_temp], lr=0.05, max_iter=50)

    def closure() -> torch.Tensor:
        optimizer.zero_grad()
        temp = torch.exp(log_temp).clamp(min=0.05, max=10.0)
        loss = criterion(logits_t / temp, labels_t)
        loss.backward()
        return loss

    optimizer.step(closure)
    return float(torch.exp(log_temp).clamp(min=0.05, max=10.0).item())


def fit_vector_scaling(
    val_logits: np.ndarray,
    val_labels: np.ndarray,
    l2_reg: float = 1e-2,
) -> dict[str, object]:
    """Fit L2-regularized vector scaling `a_c * z_c + b_c` on validation logits.

    Corrects both overconfidence and class-prior logit shifts induced by Focal Loss + class weights.
    """
    import torch
    import torch.nn as nn

    num_classes = int(val_logits.shape[1])
    logits_t = torch.tensor(val_logits, dtype=torch.float32)
    labels_t = torch.tensor(val_labels, dtype=torch.long)

    log_scales = nn.Parameter(torch.zeros(num_classes))
    biases = nn.Parameter(torch.zeros(num_classes))
    criterion = nn.CrossEntropyLoss()
    optimizer = torch.optim.LBFGS([log_scales, biases], lr=0.1, max_iter=100)

    def closure() -> torch.Tensor:
        optimizer.zero_grad()
        scales = torch.exp(log_scales).clamp(min=0.1, max=5.0)
        scaled = logits_t * scales.unsqueeze(0) + biases.unsqueeze(0)
        nll = criterion(scaled, labels_t)
        reg = l2_reg * ((scales - 1.0).pow(2).sum() + biases.pow(2).sum())
        loss = nll + reg
        loss.backward()
        return loss

    optimizer.step(closure)
    with torch.no_grad():
        scales_out = torch.exp(log_scales).clamp(min=0.1, max=5.0).cpu().numpy().tolist()
        biases_out = biases.cpu().numpy().tolist()
        # Center biases (softmax is shift-invariant) for clean interpretability
        mean_b = float(np.mean(biases_out))
        biases_out = [round(float(b - mean_b), 5) for b in biases_out]
        scales_out = [round(float(s), 5) for s in scales_out]

    return {
        "temperature": 1.0,
        "class_scales": scales_out,
        "class_biases": biases_out,
    }


def tune_three_tier_thresholds(
    violation_probs: np.ndarray,
    binary_targets: np.ndarray,
    target_auto_hide_precision: float = 0.95,
    target_recall: float = 0.90,
    mode: str = "balanced",
    min_auto_hide_count: int = 20,
    max_admin_report_rate: float = 0.20,
) -> dict[str, float]:
    """Select `(t_low, t_high)` aligned with Auto-Hide precision and Admin Recall/F1 targets."""
    grid = np.linspace(0.05, 0.98, 94)

    # 1. t_high: smallest threshold achieving >= target_auto_hide_precision with stable support
    t_high = 0.95
    min_support = min(min_auto_hide_count, max(1, int(np.sum(binary_targets == 1) * 0.05)))
    for th in grid:
        preds = violation_probs >= th
        tp = int(np.sum(preds & (binary_targets == 1)))
        fp = int(np.sum(preds & (binary_targets == 0)))
        if tp + fp < min_support:
            continue
        precision = tp / (tp + fp)
        if precision >= target_auto_hide_precision:
            t_high = float(round(th, 3))
            break

    # 2. t_low: choose either balanced F1-optimal (production) or high-recall mode
    t_low = 0.35
    total_pos = int(np.sum(binary_targets == 1))
    if total_pos > 0:
        if mode == "balanced":
            best_f1 = -1.0
            best_tl = 0.35
            for th in grid:
                if th >= t_high - 0.05:
                    break
                flagged = violation_probs >= th
                admin_rate = float(np.mean((violation_probs >= th) & (violation_probs < t_high)))
                if admin_rate > max_admin_report_rate:
                    continue
                tp = int(np.sum(flagged & (binary_targets == 1)))
                fp = int(np.sum(flagged & (binary_targets == 0)))
                fn = total_pos - tp
                prec = tp / max(tp + fp, 1)
                rec = tp / max(tp + fn, 1)
                f1 = 2 * prec * rec / max(prec + rec, 1e-9)
                if f1 > best_f1:
                    best_f1 = f1
                    best_tl = float(round(th, 3))
            t_low = best_tl
        else:
            candidates: list[float] = []
            for th in grid:
                if th >= t_high:
                    break
                recall = float(np.sum((violation_probs >= th) & (binary_targets == 1)) / total_pos)
                if recall >= target_recall:
                    candidates.append(float(round(th, 3)))
            if candidates:
                t_low = max(candidates)
            else:
                t_low = min(0.35, round(t_high - 0.15, 3))

    t_low = max(0.05, min(t_low, round(t_high - 0.05, 3)))
    return {"t_low": t_low, "t_high": t_high}
