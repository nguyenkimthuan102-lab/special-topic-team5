"""Shared Vietnamese preprocessing pipeline for both training and production serving."""

from src.preprocessing.pipeline import PhoBERTPreprocessor

__all__ = ["PhoBERTPreprocessor"]
