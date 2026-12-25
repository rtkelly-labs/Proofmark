// The values that cross between the engine and JavaScript, as docs/18-backends.md defines them.

/** An optional argument the claim left out: `undefined`, which gives a parameter its default. */
const ABSENT = undefined;

/** A value no claim can hold, with why. */
export class Unfit extends Error {}

/**
 * The JSON for a value. JavaScript has one number type, so a whole number crosses as an `int`, which CEL holds equal to
 * the double.
 * @param {unknown} value
 * @param {(value: object) => { id: string, type: string }} handle keeps an object here
 * @param {object[]} [within] the objects this one is a field of
 */
export function encode(value, handle, within = []) {
  switch (typeof value) {
    case "undefined":
      return null;
    case "boolean":
    case "string":
      return value;
    case "number":
      return Number.isSafeInteger(value) && !Object.is(value, -0) ? { int: String(value) } : { double: Object.is(value, -0) ? "-0" : String(value) };
    case "bigint":
      if (value >= -(2n ** 63n) && value < 2n ** 63n) return { int: String(value) };
      if (value >= 0n && value < 2n ** 64n) return { uint: String(value) };
      throw new Unfit(`${value} is past 64 bits, so no claim value holds it; claim a part of it`);
    case "symbol":
      throw new Unfit(`${String(value)} is a symbol, which no claim value holds`);
  }
  if (value === null) return null;
  if (within.includes(value)) throw new Unfit("a value that holds itself has no claim value; claim a part of it");
  const inner = [...within, value];
  const each = (items) => Array.from(items, (item) => encode(item, handle, inner));
  if (value instanceof Uint8Array) return { bytes: Buffer.from(value.buffer, value.byteOffset, value.byteLength).toString("base64") };
  if (value instanceof Date && !Number.isNaN(value.getTime())) return { timestamp: value.toISOString() };
  if (Array.isArray(value) || value instanceof Set || (typeof value.next === "function" && Symbol.iterator in value)) return each(value);
  if (value instanceof Map) return { map: Array.from(value, ([key, item]) => [encode(key, handle, inner), encode(item, handle, inner)]) };
  const plain = typeof value === "object" && [Object.prototype, null].includes(Object.getPrototypeOf(value));
  const fields = () => Object.entries(value).filter(([, field]) => typeof field !== "function").map(([key, field]) => [key, encode(field, handle, inner)]);
  if (plain) return { map: fields() };
  const { id, type } = handle(value);
  try {
    const view = fields();
    return view.length > 0 ? { object: id, type, view: { map: view } } : { object: id, type };
  } catch (unfit) {
    // It holds itself, or more than a claim can: it still crosses, without its fields.
    if (unfit instanceof Unfit) return { object: id, type };
    throw unfit;
  }
}

/**
 * The value of some JSON.
 * @param {any} json
 * @param {(id: string) => Function} callback makes a function for a handle
 * @param {(id: string) => object} held finds an object kept here
 */
export function decode(json, callback, held) {
  const inner = (item) => decode(item, callback, held);
  if (Array.isArray(json)) return json.map(inner);
  if (json === null || typeof json !== "object") return json;
  const [tag, body] = Object.entries(json)[0];
  switch (tag) {
    case "int":
    case "uint":
      return Number.isSafeInteger(Number(body)) ? Number(body) : BigInt(body);
    case "double":
      return Number(body);
    case "bytes":
      return new Uint8Array(Buffer.from(body, "base64"));
    case "map": {
      const entries = body.map(([key, value]) => [inner(key), inner(value)]);
      return entries.every(([key]) => typeof key === "string") ? Object.fromEntries(entries) : new Map(entries);
    }
    case "timestamp":
      return new Date(body);
    case "duration":
      // JavaScript's own durations are milliseconds.
      return Number(body.replace(/s$/, "")) * 1000;
    case "function":
      return callback(body);
    case "object":
      return held(body);
    case "absent":
      return ABSENT;
    default:
      throw new Error(`${JSON.stringify(json)} is no value of this protocol`);
  }
}
