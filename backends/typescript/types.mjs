// A TypeScript member's signatures, as its compiler reads them: every overload, with declared parameter types. The rest
// of the backend is JavaScript's, which runs the module with its types stripped.

import ts from "typescript";

const SCALARS = [
  [ts.TypeFlags.StringLike, "string"],
  [ts.TypeFlags.NumberLike, "double"],
  [ts.TypeFlags.BigIntLike, "int"],
  [ts.TypeFlags.BooleanLike, "bool"],
  [ts.TypeFlags.Undefined | ts.TypeFlags.Null | ts.TypeFlags.Void, "null"],
];
const LISTS = new Set(["Array", "ReadonlyArray", "Set", "ReadonlySet", "Iterable", "IterableIterator", "Generator"]);
const MAPS = new Set(["Map", "ReadonlyMap"]);
const NAMED = new Map([["Uint8Array", "bytes"], ["Date", "timestamp"]]);

/**
 * What describes the members of some modules by their types.
 * @param {string[]} paths each module's file
 * @returns {(steps: string[], member: { target: unknown, receiver: boolean }) => object[] | null}
 */
export function describe(paths) {
  const program = ts.createProgram(paths, { strict: true, noEmit: true, allowImportingTsExtensions: true, target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.NodeNext, moduleResolution: ts.ModuleResolutionKind.NodeNext, skipLibCheck: true });
  const checker = program.getTypeChecker();
  const roots = paths.map((path) => program.getSourceFile(path)).map((file) => file && checker.getSymbolAtLocation(file)).filter(Boolean);

  const of = (symbol) => checker.getTypeOfSymbol(symbol);
  const instance = (type) => type.getConstructSignatures()[0]?.getReturnType();

  /** The type a path of names has, from a module's exports, and whether it is reached through an instance. */
  function reach(root, steps, receiver) {
    let symbol = checker.getExportsOfModule(root).find((found) => found.name === steps[0]);
    for (const [i, step] of steps.slice(1).entries()) {
      if (!symbol) return null;
      const type = of(symbol);
      symbol = checker.getPropertyOfType(receiver && i === steps.length - 2 ? (instance(type) ?? type) : type, step);
    }
    return symbol ? of(symbol) : null;
  }

  /** A type in the protocol's spelling; `dyn` for one it has no spelling for, such as an interface. */
  function spell(type, depth = 0) {
    if (depth > 8) return "dyn";
    const inner = (one) => spell(one, depth + 1);
    if (type.isUnion()) {
      const present = type.types.filter((one) => !(one.flags & (ts.TypeFlags.Undefined | ts.TypeFlags.Null)));
      const names = [...new Set(present.map(inner))];
      if (names.length !== 1 || names[0] === "dyn") return "dyn";
      return present.length < type.types.length ? `${names[0].replace(/\?$/, "")}?` : names[0];
    }
    const scalar = SCALARS.find(([flags]) => type.flags & flags);
    if (scalar) return scalar[1];
    const name = type.symbol?.name;
    const parts = checker.getTypeArguments(type);
    if (name === "Promise" && parts.length === 1) return inner(parts[0]);
    if (NAMED.has(name)) return NAMED.get(name);
    if (checker.isTupleType(type)) return "list";
    if (LISTS.has(name) && parts.length > 0) return `list(${inner(parts[0])})`;
    if (MAPS.has(name) && parts.length === 2) return `map(${inner(parts[0])}, ${inner(parts[1])})`;
    const [call] = type.getCallSignatures();
    if (call && type.getProperties().length === 0) {
      const taken = call.getParameters();
      if (taken.some((parameter) => parameter.valueDeclaration?.dotDotDotToken)) return "function";
      return `function(${taken.map((parameter) => inner(of(parameter))).join(", ")}) -> ${inner(call.getReturnType())}`;
    }
    const values = checker.getIndexInfoOfType(type, ts.IndexKind.String);
    if (values && type.getProperties().length === 0) return `map(string, ${inner(values.type)})`;
    return type.isClass() && roots.some((root) => checker.getExportsOfModule(root).some((found) => found === type.symbol)) ? name : "dyn";
  }

  function signature(found, receiver) {
    const parameters = found.getParameters().map((parameter) => {
      const declared = parameter.valueDeclaration;
      const variadic = Boolean(declared?.dotDotDotToken);
      const type = of(parameter);
      const optional = Boolean(declared && ts.isParameter(declared) && checker.isOptionalParameter(declared));
      const item = variadic ? checker.getIndexTypeOfType(type, ts.IndexKind.Number) : optional ? checker.getNonNullableType(type) : type;
      const spelled = [declared?.type?.getText(), item && checker.typeToString(item)].filter((written) => written !== undefined);
      return { name: parameter.name, type: item ? spell(item) : "dyn", optional, variadic, spelled };
    });
    return { parameters: [...receiver, ...parameters], result: spell(found.getReturnType()) };
  }

  /** What runs for overloads, which TypeScript never lets a call name; none when the one signature is what runs. */
  function implementation(signatures) {
    const declared = signatures.map((found) => found.getDeclaration());
    const body = declared[0]?.symbol?.declarations?.find((found) => found.body && !declared.includes(found));
    return body ? [checker.getSignatureFromDeclaration(body)] : [];
  }

  return (steps, member) => {
    for (const root of roots) {
      const type = reach(root, steps, member.receiver);
      if (!type) continue;
      const receiver = member.receiver ? [{ name: "this", type: steps.at(-2) }] : [];
      const signatures = [...type.getConstructSignatures(), ...type.getCallSignatures()];
      if (signatures.length > 0) {
        return [...signatures.map((found) => signature(found, receiver)), ...implementation(signatures).map((found) => ({ ...signature(found, receiver), implementation: true }))];
      }
      if (typeof member.target !== "function" || member.receiver) return [{ parameters: receiver, result: spell(type) }];
    }
    return null;
  };
}
