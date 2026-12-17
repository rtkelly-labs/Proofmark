# Spike: is Google.Protobuf suitable for an opt-in Proofmark.Cel.Protobuf?

Throwaway evidence, not product code: nothing here is in `Proofmark.slnx`, packed or released. Do not merge.

## Verdict rules (fixed before anything was run)

**SUITABLE** only if all five hold; otherwise **HOLD OUT**.

1. **NativeAOT.** A console app with checked-in generated C# for cel-spec's `test_all_types` (proto2 and proto3)
   publishes with zero IL2026/IL3050/IL2xxx warnings attributable to the code path we'd use, and at run time does
   descriptor-driven (not per-type) work: enumerate fields; get/has/set/clear through `FieldAccessor`; repeated and
   map fields; oneofs; `Any` pack/unpack via `TypeRegistry`; wrappers; `Struct`/`Value`/`ListValue` to and from
   JSON; enums by name and number; proto2 extensions. Which features work under AOT, and which don't, is recorded.
2. **Trimming.** The same app published trimmed (not AOT) meets the same warning bar.
3. **netstandard2.0.** A netstandard2.0 library using the same APIs builds, and a net10.0 consumer of it runs.
4. **Semantics.** proto2 vs proto3 presence and defaults, and wrapper null semantics, are observable through the
   descriptor APIs without per-type code (what `has()` and default reads need).
5. **Adapter.** A minimal throwaway adapter turns a message into Proofmark `Value`s well enough to pass a sample of
   at least 20 cases from the proto3 and wrappers conformance files through the existing evaluator, OR the result
   states clearly which Proofmark.Cel seam blocks that (the "slice 0" groundwork).

"Attributable to the code path we'd use" means a warning whose origin is Google.Protobuf, the generated code or the
spike's library. Warnings are counted with `TrimmerSingleWarn=false`, so a library's warnings are listed one by one
instead of being folded into a single IL2104.

Also measured: the size Google.Protobuf adds to an AOT binary, publish time, and maintenance signals (release
cadence, open C# AOT/trimming issues on protocolbuffers/protobuf).

## Layout

- `proto/` — cel-spec's `test_all_types` sources, verbatim from cel-expr/cel-conformance `52622f3` (Apache-2.0).
- `Generated/` — the C# protoc generates from them, checked in.
- `Spike.Library/` — netstandard2.0: the generated code, the descriptor-driven probes and the throwaway adapter.
- `Spike.App/` — net10.0 console (NativeAOT, or trimmed), which runs the probes and the conformance sample.
- `Directory.Build.*` — stop the repository's Paket and foundations baseline from applying here.

The results are in `RESULTS.md`.
