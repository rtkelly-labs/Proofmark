"""The conformance kit's library in Python: what backends/conformance claims."""

import os
import time
from collections.abc import Callable
from dataclasses import dataclass
from typing import Any


class DivideByZero(Exception):
    pass


@dataclass(frozen=True)
class Point:
    x: int
    y: int

    def translate(self, dx: int, dy: int) -> "Point":
        return Point(self.x + dx, self.y + dy)


class Counter:
    def __init__(self, count: int) -> None:
        self.count = count

    def increment(self) -> int:
        self.count += 1
        return self.count


class Kit:
    version = "1.0"

    @staticmethod
    def echo(value: Any) -> Any:
        return value

    @staticmethod
    def add(a: int, b: int) -> int:
        return a + b

    @staticmethod
    def scale(x: float, by: float = 2.0) -> float:
        return x * by

    @staticmethod
    def join(separator: str, *parts: str) -> str:
        return separator.join(parts)

    @staticmethod
    def describe(value: Any) -> str:
        return "int" if isinstance(value, int) else "string"

    @staticmethod
    def divide(a: int, b: int) -> int:
        if b == 0:
            raise DivideByZero(f"{a} / 0")
        return a // b

    @staticmethod
    def split(text: str, separator: str = ",") -> list[str]:
        return text.split(separator)

    @staticmethod
    def tally(words: list[str]) -> dict[str, int]:
        return {word: words.count(word) for word in words}

    @staticmethod
    def apply(x: int, f: Callable[[int], int]) -> int:
        return f(x)

    @staticmethod
    def combine(x: int, y: int, f: Callable[[int, int], int]) -> int:
        return f(x, y)

    @staticmethod
    def map(items: list[int], f: Callable[[int], int]) -> list[int]:
        return [f(item) for item in items]

    @staticmethod
    def each(items: list[int], visit: Callable[[int], None]) -> None:
        for item in items:
            visit(item)

    @staticmethod
    def orElse(value: int | None, fallback: Callable[[], int]) -> int:
        return fallback() if value is None else value

    @staticmethod
    def shout(text: str) -> str:
        print(text)
        print(text, end="")
        return text.upper()

    @staticmethod
    def exit(code: int) -> None:
        os._exit(code)

    @staticmethod
    def sleep(milliseconds: int) -> int:
        time.sleep(milliseconds / 1000)
        return milliseconds
