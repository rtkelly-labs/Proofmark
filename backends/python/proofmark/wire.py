"""The values that cross between the engine and Python, as docs/18-backends.md defines them."""

from __future__ import annotations

import base64
import collections.abc
import dataclasses
import datetime
import enum
import math
import types
from typing import Any

ABSENT = object()
"""An optional argument the claim left out."""

_LAZY = (types.GeneratorType, map, filter, zip, range, enumerate, reversed, type({}.keys()), type({}.values()), type({}.items()))
_EPOCH = datetime.datetime(1970, 1, 1, tzinfo=datetime.timezone.utc)


class Unfit(Exception):
    """A value no claim can hold, with why."""


def encode(value: Any, handle: Any) -> Any:
    """The JSON for a value; ``handle`` keeps an object here and gives its id and its type's name."""
    if value is None or isinstance(value, (bool, str)) and type(value) in (bool, str):
        return value
    if type(value) is int:
        if -(2**63) <= value < 2**63:
            return {"int": str(value)}
        if 0 <= value < 2**64:
            return {"uint": str(value)}
        raise Unfit(f"{value} is past 64 bits, so no claim value holds it; claim a part of it")
    if type(value) is float:
        return {"double": repr(value) if math.isfinite(value) else "NaN" if value != value else "Infinity" if value > 0 else "-Infinity"}
    if isinstance(value, (bytes, bytearray, memoryview)):
        return {"bytes": base64.b64encode(bytes(value)).decode()}
    if isinstance(value, datetime.datetime):
        moment = value if value.tzinfo else value.replace(tzinfo=datetime.timezone.utc)
        return {"timestamp": moment.astimezone(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%fZ")}
    if isinstance(value, datetime.timedelta):
        micros = value // datetime.timedelta(microseconds=1)
        return {"duration": f"{'-' if micros < 0 else ''}{abs(micros) // 10**6}.{abs(micros) % 10**6:06d}s"}
    if isinstance(value, collections.abc.Mapping):
        return {"map": [[encode(k, handle), encode(v, handle)] for k, v in value.items()]}
    if isinstance(value, (set, frozenset)):
        # A set has no order, so its items are put in one.
        return [encode(item, handle) for item in sorted(value, key=lambda item: (type(item).__name__, item if isinstance(item, (int, float, str, bytes)) else repr(item)))]
    if isinstance(value, _LAZY) or type(value) in (list, tuple):
        return [encode(item, handle) for item in value]
    identity, name = handle(value)
    fields = _fields(value)
    try:
        view = {} if fields is None else {"view": {"map": [[key, encode(field, handle)] for key, field in fields.items()]}}
    except (RecursionError, Unfit):
        # It holds itself, or more than a claim can: it still crosses, without its fields.
        view = {}
    return {"object": identity, "type": name, **view}


def decode(json: Any, function: Any, held: Any) -> Any:
    """The value of some JSON; ``function`` makes a callable for a handle, and ``held`` finds an object kept here."""
    if isinstance(json, list):
        return [decode(item, function, held) for item in json]
    if not isinstance(json, dict):
        return json
    (tag, body), *_ = json.items()
    if tag in ("int", "uint"):
        return int(body)
    if tag == "double":
        return float(body)
    if tag == "bytes":
        return base64.b64decode(body)
    if tag == "map":
        return {_key(decode(key, function, held)): decode(value, function, held) for key, value in body}
    if tag == "timestamp":
        whole, _, fraction = body.removesuffix("Z").partition(".")
        moment = datetime.datetime.strptime(whole, "%Y-%m-%dT%H:%M:%S").replace(tzinfo=datetime.timezone.utc)
        return moment + datetime.timedelta(microseconds=int(fraction.ljust(6, "0")[:6] or 0))
    if tag == "duration":
        sign, digits = (-1, body[1:]) if body.startswith("-") else (1, body)
        whole, _, fraction = digits.removesuffix("s").partition(".")
        return sign * datetime.timedelta(seconds=int(whole), microseconds=int(fraction.ljust(6, "0")[:6] or 0))
    if tag == "function":
        return function(body)
    if tag == "object":
        return held(body)
    if tag == "absent":
        return ABSENT
    raise ValueError(f"{json} is no value of this protocol")


def _key(value: Any) -> Any:
    return tuple(value) if isinstance(value, list) else value


def _fields(value: Any) -> dict[str, Any] | None:
    """An object's public fields, which an outcome can read; None for one that shows none."""
    if dataclasses.is_dataclass(value):
        return {field.name: getattr(value, field.name) for field in dataclasses.fields(value) if not field.name.startswith("_") and hasattr(value, field.name)}
    if isinstance(value, enum.Enum):
        return {"name": value.name, "value": value.value}
    if isinstance(value, tuple) and hasattr(value, "_fields"):
        return dict(zip(value._fields, value))
    slots = [name for cls in type(value).__mro__ for name in _names(getattr(cls, "__slots__", ()))]
    fields = {name: getattr(value, name) for name in slots if hasattr(value, name)} | getattr(value, "__dict__", {})
    public = {name: field for name, field in fields.items() if not name.startswith("_")}
    return public or None


def _names(slots: Any) -> tuple[str, ...]:
    return (slots,) if isinstance(slots, str) else tuple(slots)
