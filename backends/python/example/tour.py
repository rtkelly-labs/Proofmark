"""A tour of claims in Python: every claim in these docstrings is run, and so is the doctest beside them."""

import re
from collections.abc import Callable
from dataclasses import dataclass


def slug(title: str) -> str:
    """A title as a link has it.

    A doctest is a session to read; claims are the cases around it. Each tool runs its own.

    >>> slug("Hello, World")
    'hello-world'

    ```claims
    "Hello, World" -- slug() --> "hello-world"
    "  two   words  " -- slug() --> "two-words"
    "" -- slug() --> ""
    ```
    """
    return "-".join(re.findall(r"[a-z0-9]+", title.lower()))


class NoShares(Exception):
    pass


def share(cents: int, ways: int) -> list[int]:
    """Shares an amount out; the first shares take what is left over.

    ```claims
    (bill = 100)
    bill, 4 -- share() --> [25, 25, 25, 25]
    bill, 3 -- share() --> [34, _, 33]
    bill, 3 -- share().size() --> 3
    bill, 0 -- share() --> throws NoShares
    cents: 11, ways: 4 -- share() -->
        [3, 3, 3, 2]
    ```
    """
    if ways < 1:
        raise NoShares(ways)
    return [cents // ways + (i < cents % ways) for i in range(ways)]


class GaveUp(Exception):
    pass


def retry(times: int, send: Callable[[int], bool]) -> int:
    """Sends until it works, and gives the attempt that did.

    ```claims
    3 -- retry(attempt => true) --> 1
    3 -- retry(attempt => attempt == 2) --> 2
    3 -- retry(attempt => false) --> throws GaveUp
    ```
    """
    for attempt in range(1, times + 1):
        if send(attempt):
            return attempt
    raise GaveUp(times)


def notify(names: list[str], send: Callable[[str], None]) -> None:
    """Sends to each name. `send` is defined nowhere, so it stands in and records its calls.

    ```claims
    ["ada", "bob"] -- notify(send) --> send("bob") runs
    [] -- notify(send) --> runs    (send not called)
    ```
    """
    for name in names:
        send(name)


class Overdrawn(Exception):
    pass


@dataclass(frozen=True)
class Account:
    owner: str
    balance: int = 0

    def withdraw(self, amount: int) -> "Account":
        """The account with less in it.

        ```claims
        (ada = Account("ada", 100))
        ada -- withdraw(30) --> Account("ada", 70)
        ada -- withdraw(30).withdraw(70).balance --> 0
        ada -- withdraw(101) --> throws Overdrawn
        ```

        It gives a new account, so this does not hold:

        ```claims fails
        (ada = Account("ada", 100))
        ada -- withdraw(30) --> ada
        ```
        """
        if amount > self.balance:
            raise Overdrawn(self.owner)
        return Account(self.owner, self.balance - amount)
