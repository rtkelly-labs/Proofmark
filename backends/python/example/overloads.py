"""One name for two things: which overload a comment's claims are about."""

from typing import overload


@overload
def width(value: int) -> str:
    """The digits it takes.

    ```claims
    1234 -- width() --> "4 digits"
    ```

    A text is the other overload's, whatever would run:

    ```claims refuses PM1005
    "tea" -- width() --> "3 letters"
    ```
    """


@overload
def width(value: str, unit: str = "letters") -> str:
    """The letters it takes.

    ```claims
    "tea" -- width() --> "3 letters"
    "tea" -- width(unit: "chars") --> "3 chars"
    ```
    """


def width(value: int | str, unit: str = "digits") -> str:
    """How wide a value is. What runs for every overload is documented for all of them.

    ```claims
    1234 -- width() --> "4 digits"
    "tea" -- width("letters") --> "3 letters"
    ```
    """
    return f"{len(str(value))} {unit if unit != 'digits' or isinstance(value, int) else 'letters'}"
