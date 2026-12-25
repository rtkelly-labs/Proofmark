"""Runs Proofmark claims against Python code.

``python -m proofmark shop`` serves the module ``shop`` to ``proofmark run``; under pytest, the plugin runs each
``.claims`` file it collects.
"""

from .backend import Backend, serve
from .runner import ClaimResult, run

__all__ = ["Backend", "ClaimResult", "run", "serve"]
