from collections.abc import Callable
from dataclasses import dataclass

PRICES = {"tea": 250, "mug": 650}


class NotFound(Exception):
    pass


class Shop:
    @staticmethod
    def price(name: str) -> int:
        """What one item costs.

        ```claims
        Shop.price
            "tea" -- price() --> 250
            "hat" -- price() --> throws NotFound
        ```
        """
        if name not in PRICES:
            raise NotFound(name)
        return PRICES[name]

    @staticmethod
    def total(names: list[str], discount: Callable[[int], int]) -> int:
        return sum(discount(Shop.price(name)) for name in names)

    @staticmethod
    def receipt(names: list[str], line: Callable[[str, int], None]) -> None:
        for name in names:
            line(name, Shop.price(name))


@dataclass(frozen=True)
class Cart:
    owner: str
    names: tuple[str, ...] = ()

    def add(self, name: str) -> "Cart":
        return Cart(self.owner, (*self.names, name))

    def total(self) -> int:
        return Shop.total(list(self.names), lambda price: price)
