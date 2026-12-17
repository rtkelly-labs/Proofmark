# Vendored conformance data

These files are copied verbatim from [cel-expr/cel-conformance](https://github.com/cel-expr/cel-conformance) at
commit `52622f3`, path `tests/simple/testdata/`, under the Apache License 2.0 (`LICENSE` in this folder).

A file is vendored once strict CEL covers some of it. Each vendored case that doesn't hold is listed, with a reason, in
`../skips.txt`; the suite fails if a skipped case starts passing or a skip entry matches nothing. A reason that starts
`depends on the host:` may pass or fail, since it turns on what the host provides (a time zone's database entry).

These files are not vendored yet. Each needs something strict CEL doesn't have:

| File | Cases | Needs |
|---|---|---|
| `dynamic.textproto` | 226 | proto messages: `google.protobuf` wrappers, `Struct`, `Value`, `Any` |
| `proto2.textproto`, `proto3.textproto`, `proto2_ext.textproto` | 118, 129, 18 | proto messages and their descriptors |
| `wrappers.textproto`, `enums.textproto` | 51, 39 | proto wrapper messages; proto enums |
| `optionals.textproto` | 112 | optional values: `optional.of()`, `?.` and `[?]` (a cel-go extension, new syntax) |
| `string_ext.textproto` | 216 | cel-go's strings extension: `charAt`, `indexOf`, `split`, `format` … |
| `math_ext.textproto` | 199 | cel-go's math extension: `math.greatest`, `math.round`, bitwise operations … |
| `sets_ext.textproto`, `lists_ext.textproto` | 112, 52 | cel-go's sets and lists extensions |
| `network_ext.textproto`, `regex_ext.textproto` | 69, 56 | cel-go's `ip`/`cidr` and `regex` extensions |
| `block_ext.textproto`, `bindings_ext.textproto`, `encoders_ext.textproto` | 37, 8, 4 | `cel.block`, `cel.bind` and `base64` extensions |
| `unknowns.textproto` | 0 | nothing: the file has no cases |
