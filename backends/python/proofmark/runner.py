"""Runs claims from Python: starts ``proofmark run`` over this backend and reads its results."""

from __future__ import annotations

import dataclasses
import json
import os
import shutil
import subprocess
import sys


@dataclasses.dataclass(frozen=True)
class ClaimResult:
    """One claim's result; ``code`` and ``message`` are None when it holds."""

    file: str
    line: int
    column: int
    member: str
    claim: str
    outcome: str
    code: str | None
    message: str | None


def run(paths: list[str], modules: list[str], directory: str | None = None) -> list[ClaimResult]:
    """Runs the claims of some files against some modules; ``PROOFMARK`` names the engine when it is not on the path."""
    engine = os.environ.get("PROOFMARK") or shutil.which("proofmark")
    if engine is None:
        raise RuntimeError("the proofmark command is not on the path; install it, or set PROOFMARK to it")
    done = subprocess.run([engine, "run", *paths, "--format", "json", "--", sys.executable, "-m", "proofmark", *modules], cwd=directory, stdout=subprocess.PIPE, text=True, encoding="utf-8", check=False)
    if done.returncode not in (0, 1):
        raise RuntimeError(f"proofmark run failed with exit code {done.returncode}")
    return [ClaimResult(**claim) for claim in json.loads(done.stdout)["claims"]]
