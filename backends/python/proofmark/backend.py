"""The Python backend: binds a claim's member to Python code and calls it (docs/18-backends.md)."""

from __future__ import annotations

import asyncio
import collections.abc
import dataclasses
import datetime
import importlib
import importlib.util
import inspect
import json
import pathlib
import sys
import types
import typing
from typing import Any

from .wire import ABSENT, Unfit, decode, encode

PROTOCOL = 1
# Where Python code holds claims: in a fence in a docstring, which is under what it documents.
COMMENTS = {"files": [".py"], "above": True}
_RECORD = "\x1e"
_MISSING = object()
_SCALARS = {int: "int", float: "double", bool: "bool", str: "string", bytes: "bytes", type(None): "null", datetime.datetime: "timestamp", datetime.timedelta: "duration", Any: "dyn", inspect.Parameter.empty: "dyn"}
_LISTS = (list, tuple, set, frozenset, collections.abc.Iterable, collections.abc.Sequence, collections.abc.Collection, collections.abc.Iterator, collections.abc.Generator, collections.abc.Set)
_MAPS = (dict, collections.abc.Mapping, collections.abc.MutableMapping)


class _CallbackThrew(Exception):
    """What a function the claim passed threw, when it was not thrown by this process."""

    def __init__(self, names: list[str], message: str) -> None:
        super().__init__(message)
        self.names = names


class _Member:
    """A member a claim names: what to call, or a property's value, with the parameters it takes."""

    def __init__(self, target: Any, parameters: list[inspect.Parameter], hints: dict[str, Any], receiver: type | None) -> None:
        # Python writes keyword-only parameters after the variadic one, but the protocol's variadic parameter is its last.
        parameters = sorted(parameters, key=lambda parameter: parameter.kind is parameter.VAR_POSITIONAL)
        self.target, self.parameters, self.hints, self.receiver = target, parameters, hints, receiver
        self.overloads: list[_Member] = []

    def call(self, arguments: list[Any]) -> Any:
        positional, named = [], {}
        for i, value in enumerate(arguments):
            parameter = self.parameters[min(i, len(self.parameters) - 1)]
            if value is ABSENT:
                continue
            # Past an argument left out, the rest go by name.
            if parameter.kind is parameter.KEYWORD_ONLY or (ABSENT in arguments[:i] and parameter.kind is parameter.POSITIONAL_OR_KEYWORD):
                named[parameter.name] = value
            else:
                positional.append(value)
        result = self.target(*positional, **named)
        return asyncio.run(_awaited(result)) if inspect.isawaitable(result) else result


async def _awaited(result: Any) -> Any:
    return await result


class Backend:
    """Serves the members of some modules over a pair of text streams."""

    def __init__(self, modules: list[types.ModuleType], reader: Any, writer: Any) -> None:
        self._modules, self._reader, self._writer = modules, reader, writer
        self._members: dict[str, _Member | None] = {}
        self._held: dict[str, Any] = {}
        self._thrown: BaseException | None = None
        self._made = 0

    def serve(self) -> None:
        """Answers requests until the engine closes the stream."""
        while (request := self._receive()) is not None:
            self._answer(request)

    def _receive(self) -> dict[str, Any] | None:
        line = self._reader.readline()
        return json.loads(line) if line else None

    def _send(self, message: dict[str, Any]) -> None:
        # The code under test may have printed without ending its line; a message starts at its own mark.
        self._writer.write(f"{_RECORD}{json.dumps(message)}\n")
        self._writer.flush()

    def _answer(self, request: dict[str, Any]) -> None:
        try:
            answer = self._do(request)
        except Unfit as unfit:
            answer = {"refused": str(unfit)}
        except Exception as fault:
            answer = {"error": f"{type(fault).__name__}: {fault}"}
        self._send(answer)

    def _do(self, request: dict[str, Any]) -> dict[str, Any]:
        match request["op"]:
            case "hello":
                return {"hello": {"protocol": PROTOCOL, "language": "Python", "comments": COMMENTS}}
            case "bind":
                member = self._bind(request["member"])
                if member is None:
                    return {"bound": []}
                signatures = [self._signature(overload) for overload in member.overloads or [member]]
                return {"bound": [*signatures, {**self._signature(member), "implementation": True}] if member.overloads else signatures}
            case "call":
                bound = self._bind(request["member"])
                member = bound.overloads[request["overload"]] if bound.overloads else bound
                arguments = [self._decode(argument) for argument in request["arguments"]]
                try:
                    result = member.call(arguments)
                    # A generator runs as it is read, so what it throws is the member's.
                    return {"value": encode(result, self._handle)}
                except Unfit:
                    raise
                except (Exception, SystemExit) as thrown:
                    if isinstance(thrown, SystemExit):
                        raise
                    self._thrown = thrown
                    return {"threw": self._describe(thrown)}
            case "show":
                return {"value": encode(self._decode(request["object"]), self._handle)}
            case "equal":
                return {"value": bool(self._decode(request["left"]) == self._decode(request["right"]))}
            case "reset":
                self._held.clear()
                self._thrown = None
                return {"value": None}
        return {"error": f"there is no op '{request['op']}'"}

    def _describe(self, thrown: BaseException) -> dict[str, Any]:
        if isinstance(thrown, _CallbackThrew):
            return {"types": thrown.names, "message": str(thrown)}
        return {"types": [self._name(cls) for cls in type(thrown).__mro__ if cls is not object], "message": str(thrown)}

    def _invoke(self, function: str, arguments: tuple[Any, ...]) -> Any:
        self._send({"op": "invoke", "function": function, "arguments": [encode(argument, self._handle) for argument in arguments]})
        while (message := self._receive()) is not None:
            if "op" in message:
                self._answer(message)
            elif "threw" in message:
                # Its own exception, when it was thrown here, so the code under test can catch it.
                if self._thrown is not None and self._describe(self._thrown) == message["threw"]:
                    raise self._thrown
                raise _CallbackThrew(message["threw"]["types"], message["threw"]["message"])
            else:
                return self._decode(message["value"])
        raise SystemExit("the engine has gone")

    def _decode(self, value: Any) -> Any:
        return decode(value, lambda function: lambda *arguments: self._invoke(function, arguments), self._held.__getitem__)

    def _handle(self, value: Any) -> tuple[str, str]:
        self._made += 1
        identity = f"o{self._made}"
        self._held[identity] = value
        return identity, self._name(type(value))

    def _name(self, cls: type) -> str:
        """The name a claim finds a type by: ``Cart`` or ``orders.Cart`` in the modules served, else its full name."""
        if cls.__module__ == "builtins" or self._find(cls.__qualname__) is cls:
            return cls.__qualname__
        return f"{cls.__module__}.{cls.__qualname__}"

    def _find(self, name: str) -> Any:
        """What a dotted name is in the modules served, by a path from inside one or from its own name."""
        for module in self._modules:
            parts = name.split(".")
            found = _walk(module, parts)
            own = module.__name__.split(".")
            if found is _MISSING and parts[: len(own)] == own:
                found = _walk(module, parts[len(own) :])
            if found is not _MISSING:
                return found
        return _MISSING

    def _bind(self, name: str) -> _Member | None:
        if name not in self._members:
            self._members[name] = self._member(name)
        return self._members[name]

    def _member(self, name: str) -> _Member | None:
        owner_name, _, own = name.rpartition(".")
        owner = self._find(owner_name) if owner_name else _MISSING
        if inspect.isclass(owner):
            raw = inspect.getattr_static(owner, own, _MISSING)
            if isinstance(raw, property):
                return _Member(raw.fget, [_receiver()], {}, owner)
            # An instance's own field: a dataclass keeps its default on the class.
            if isinstance(raw, types.MemberDescriptorType) or dataclasses.is_dataclass(owner) and any(field.name == own for field in dataclasses.fields(owner)):
                return None
            if inspect.isfunction(raw) or inspect.ismethoddescriptor(raw) and not isinstance(raw, (staticmethod, classmethod)):
                target = getattr(owner, own)
                parameters = _parameters(target)
                member = _Member(target, [_receiver(), *parameters[1:]], _hints(target), owner)
                member.overloads = [_Member(target, [_receiver(), *_parameters(each)[1:]], _hints(each), owner) for each in _overloads(target)]
                return member
        found = self._find(name)
        if found is _MISSING or inspect.ismodule(found):
            return None
        if callable(found):
            own = found.__init__ if inspect.isclass(found) else found
            # What Python fills itself, self or cls, is no parameter.
            given = 1 if own is not found or inspect.ismethod(found) else 0
            member = _Member(found, _parameters(found), _hints(own), None)
            member.overloads = [_Member(found, _parameters(each)[given:], _hints(each), None) for each in _overloads(own)]
            return member
        return _Member(lambda: found, [], {}, None)

    def _signature(self, member: _Member) -> dict[str, Any]:
        parameters = []
        for i, parameter in enumerate(member.parameters):
            receiver = i == 0 and member.receiver is not None
            if parameter.kind is not parameter.VAR_KEYWORD:
                spelled = {} if receiver else {"spelled": _spelled(parameter.annotation)}
                parameters.append({
                    **spelled,
                    "name": parameter.name,
                    "type": self._name(member.receiver) if receiver else self._type(member.hints.get(parameter.name, Any)),
                    "optional": parameter.default is not parameter.empty,
                    "variadic": parameter.kind is parameter.VAR_POSITIONAL,
                    "named": parameter.kind is parameter.KEYWORD_ONLY,
                })
        result = self._name(member.target) if inspect.isclass(member.target) else self._type(member.hints.get("return", Any))
        return {"parameters": parameters, "result": result}

    def _type(self, hint: Any) -> str:
        if hint in _SCALARS if isinstance(hint, collections.abc.Hashable) else False:
            return _SCALARS[hint]
        origin, arguments = typing.get_origin(hint) or hint, typing.get_args(hint)
        if origin in (typing.Union, types.UnionType):
            others = [argument for argument in arguments if argument is not type(None)]
            return f"{self._type(others[0])}?" if len(others) == 1 and len(arguments) == 2 and self._type(others[0]) != "dyn" else "dyn"
        if origin is typing.Annotated or isinstance(hint, typing.TypeVar):
            return self._type(arguments[0]) if arguments else "dyn"
        if origin in (collections.abc.Awaitable, collections.abc.Coroutine):
            return self._type(arguments[-1]) if arguments else "dyn"
        if origin is collections.abc.Callable:
            if not arguments or arguments[0] is Ellipsis:
                return "function"
            return f"function({', '.join(self._type(argument) for argument in arguments[0])}) -> {self._type(arguments[1])}"
        if origin in _MAPS:
            return f"map({self._type(arguments[0])}, {self._type(arguments[1])})" if len(arguments) == 2 else "map"
        if origin in _LISTS:
            uniform = len(arguments) == 1 or len(arguments) == 2 and arguments[1] is Ellipsis
            return f"list({self._type(arguments[0])})" if uniform else "list"
        # An abstract type or a protocol takes objects that never name it, so only a concrete class is a type to check.
        return self._name(origin) if inspect.isclass(origin) and self._find(origin.__qualname__) is origin and not inspect.isabstract(origin) else "dyn"


def _receiver() -> inspect.Parameter:
    return inspect.Parameter("self", inspect.Parameter.POSITIONAL_ONLY)


def _walk(module: types.ModuleType, parts: list[str]) -> Any:
    found: Any = module
    for i, part in enumerate(parts):
        inner = getattr(found, part, _MISSING)
        if inner is _MISSING and inspect.ismodule(found) and hasattr(found, "__path__"):
            path = f"{found.__name__}.{part}"
            inner = importlib.import_module(path) if importlib.util.find_spec(path) else _MISSING
        if inner is _MISSING:
            return _MISSING
        found = inner
    return found


def _parameters(target: Any) -> list[inspect.Parameter]:
    try:
        parameters = inspect.signature(target).parameters.values()
    except (ValueError, TypeError):
        # Some of CPython's own functions state no signature: they take what they are given.
        return [inspect.Parameter("arguments", inspect.Parameter.VAR_POSITIONAL)]
    return [parameter for parameter in parameters if parameter.kind is not parameter.VAR_KEYWORD]


def _overloads(target: Any) -> list[Any]:
    """What ``@typing.overload`` declared of a function, which Python has kept since 3.11."""
    function = getattr(target, "__func__", target)
    return list(typing.get_overloads(function)) if inspect.isfunction(function) and hasattr(typing, "get_overloads") else []


def _spelled(annotation: Any) -> list[str]:
    """An annotation as its source has it: a string may be one there, or be there for ``from __future__ import annotations``."""
    if annotation is inspect.Parameter.empty:
        return [""]
    return [annotation, repr(annotation)] if isinstance(annotation, str) else [inspect.formatannotation(annotation)]


def _hints(target: Any) -> dict[str, Any]:
    try:
        return typing.get_type_hints(target)
    except Exception:
        # A hint that names what isn't there says nothing of the type.
        return {}


def load(name: str) -> types.ModuleType:
    """A module by its name, or by its file's path."""
    path = pathlib.Path(name)
    if path.suffix != ".py":
        return importlib.import_module(name)
    spec = importlib.util.spec_from_file_location(path.stem, path)
    if spec is None or spec.loader is None:
        raise ImportError(f"{name} is no Python file")
    module = importlib.util.module_from_spec(spec)
    sys.modules[path.stem] = module
    sys.path.insert(0, str(path.resolve().parent))
    spec.loader.exec_module(module)
    return module


def serve(names: list[str]) -> None:
    """Serves the named modules on this process's standard input and output."""
    if "" not in sys.path:
        sys.path.insert(0, "")
    # The code under test reads an empty input, never the engine's messages.
    reader, sys.stdin = open(sys.stdin.fileno(), encoding="utf-8", newline="\n", closefd=False), open("/dev/null" if sys.platform != "win32" else "nul", encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    Backend([load(name) for name in names], reader, sys.stdout).serve()
