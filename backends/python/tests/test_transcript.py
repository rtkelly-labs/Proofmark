"""The commands docs/17-cli.md shows, each printing exactly what the page says."""

import os
import pathlib
import subprocess

FOLDER = pathlib.Path(__file__).parents[1]


def test_each_command_prints_what_the_transcript_shows() -> None:
    commands = (FOLDER / "transcript" / "run.transcript").read_text(encoding="utf-8").split("$ proofmark ")[1:]
    assert commands
    for shown in commands:
        command, _, printed = shown.partition("\n")
        done = subprocess.run([os.environ.get("PROOFMARK", "proofmark"), *command.split()], cwd=FOLDER, stdout=subprocess.PIPE, text=True, encoding="utf-8", check=False)
        assert f"{done.stdout}# exit {done.returncode}\n" == printed
