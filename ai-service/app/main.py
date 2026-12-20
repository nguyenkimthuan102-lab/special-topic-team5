"""Backwards-compatible ASGI entrypoint forwarding to production PhoBERT FastAPI app."""

from src.serving.app import app, create_app

__all__ = ["app", "create_app"]
