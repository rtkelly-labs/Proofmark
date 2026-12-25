"""The pytest plugin, run by pytest itself over claims that hold, that don't, and that can't be run."""

import pathlib

import pytest

pytest_plugins = ["pytester"]

SHOP = """
def price(name: str) -> int:
    print("looking up", name)
    return {"tea": 250}[name]
"""


@pytest.fixture(autouse=True)
def plugin(monkeypatch: pytest.MonkeyPatch) -> None:
    """The package as this folder has it, installed or not."""
    monkeypatch.setenv("PYTHONPATH", str(pathlib.Path(__file__).parents[1]))


@pytest.fixture
def shop(pytester: pytest.Pytester) -> pytest.Pytester:
    pytester.makepyfile(shop=SHOP)
    pytester.makeini("[pytest]\nproofmark_modules = shop\n")
    return pytester


def run(shop: pytest.Pytester, claims: str, *arguments: str) -> pytest.RunResult:
    shop.makefile(".claims", shop=claims)
    return shop.runpytest_subprocess("-p", "proofmark.pytest_plugin", *arguments)


def test_each_claim_is_a_test(shop: pytest.Pytester) -> None:
    result = run(shop, '''
        price
            "tea" -- price() --> 250
            "tea" -- price() --> 300
            "hat" -- price() --> throws KeyError
            "tea" -- cost() --> 250
    ''', "-rA")
    result.assert_outcomes(passed=2, failed=2)
    result.stdout.fnmatch_lines(["*PM0501*it gave 250*", "*PM1004*has no member 'cost'*"])


def test_a_file_with_no_claims_is_an_error(shop: pytest.Pytester) -> None:
    run(shop, "# Nothing yet.\n").assert_outcomes(errors=1)


def test_a_claims_block_in_a_docstring_or_a_page_is_collected(shop: pytest.Pytester) -> None:
    block = '```claims\nprice\n    "tea" -- price() --> {}\n```\n'
    shop.makepyfile(shop=SHOP + '    r"""\n' + indented(block.format(250)) + '    """\n')
    shop.makefile(".md", readme=block.format(300))
    # A block a string holds is no block, so the file is a plain module.
    shop.makepyfile(test_text='def test_text():\n    assert "```claims" in "```claims"\n')
    result = shop.runpytest_subprocess("-p", "proofmark.pytest_plugin", "-rA")
    result.assert_outcomes(passed=2, failed=1)
    result.stdout.fnmatch_lines(["*PM0501*it gave 250*"])


def indented(text: str) -> str:
    return "".join(f"    {line}\n" for line in text.splitlines())


def test_claims_files_are_left_alone_until_modules_are_named(pytester: pytest.Pytester) -> None:
    pytester.makefile(".claims", shop="not claims")
    assert pytester.runpytest_subprocess("-p", "proofmark.pytest_plugin").ret == pytest.ExitCode.NO_TESTS_COLLECTED
