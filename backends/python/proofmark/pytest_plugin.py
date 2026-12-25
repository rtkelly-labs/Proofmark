"""Collects ``.claims`` files, and Python files and Markdown pages with a ```claims block, under pytest: each claim is a
test, and one that can't run fails."""

from __future__ import annotations

from collections.abc import Iterator

import pytest

from .runner import ClaimResult, run


def pytest_addoption(parser: pytest.Parser) -> None:
    parser.addini("proofmark_modules", "The modules, or .py files, whose members .claims files name", type="args", default=[])


def pytest_collect_file(file_path, parent):  # noqa: ANN001, ANN201
    if parent.config.getini("proofmark_modules") and has_claims(file_path):
        return ClaimsFile.from_parent(parent, path=file_path)
    return None


def has_claims(file_path) -> bool:  # noqa: ANN001
    """Whether a file is all claims, or may have a block of them; the run says whether it does."""
    return file_path.suffix == ".claims" or (file_path.suffix in {".py", ".md"} and b"```claims" in file_path.read_bytes())


class ClaimsFile(pytest.File):
    def collect(self) -> Iterator[pytest.Item]:
        results = run([str(self.path)], self.config.getini("proofmark_modules"), str(self.config.rootpath))
        if not results and self.path.suffix == ".claims":
            raise self.CollectError(f"{self.path.name} has no claims")
        for result in results:
            yield ClaimItem.from_parent(self, name=f"{result.line}: {result.claim}", result=result)


class ClaimItem(pytest.Item):
    def __init__(self, *, result: ClaimResult, **kwargs) -> None:  # noqa: ANN003
        super().__init__(**kwargs)
        self.result = result

    def runtest(self) -> None:
        if self.result.outcome != "passed":
            raise ClaimFailed(f"{self.result.code} {self.result.message}")

    def repr_failure(self, excinfo, style=None):  # noqa: ANN001, ANN201
        return str(excinfo.value) if isinstance(excinfo.value, ClaimFailed) else super().repr_failure(excinfo, style)

    def reportinfo(self):  # noqa: ANN201
        return self.path, self.result.line - 1, f"{self.result.member}: {self.result.claim}"


class ClaimFailed(Exception):
    """A claim that does not hold, or can't be run."""
