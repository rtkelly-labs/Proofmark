// The JavaScript backend: binds a claim's member to an export and calls it (docs/18-backends.md).

import { readSync, writeSync } from "node:fs";
import { basename, extname, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { isDeepStrictEqual } from "node:util";
import { Unfit, decode, encode } from "./wire.mjs";

const PROTOCOL = 1;
// Where the code holds claims: after JSDoc's @example, as well as in a fence.
const COMMENTS = { files: [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"], blocks: [{ open: "@example" }] };
const RECORD = "\x1e";

/** What a function the claim passed threw, when it was not thrown by this process. */
class CallbackThrew extends Error {
  constructor(types, message) {
    super(message);
    this.types = types;
  }
}

/**
 * @typedef {{ name: string, type?: string, optional?: boolean, variadic?: boolean }} Parameter
 * @typedef {{ parameters: Parameter[], result?: string }} Signature
 * @typedef {{ call: (values: unknown[]) => unknown, target: unknown, receiver: boolean, signatures: Signature[] }} Member
 */

/** Serves the exports of some modules over a stream of lines. */
export class Backend {
  #modules;
  #describe;
  #language;
  #members = new Map();
  #held = new Map();
  #thrown = null;
  #made = 0;
  #read;
  #write;

  /**
   * @param {{ name: string, exports: Record<string, unknown> }[]} modules
   * @param {{ read?: () => string | null, write?: (line: string) => void, language?: string, describe?: (path: string[], member: Member) => Signature[] | null }} [options]
   *   `describe` gives a member's signatures when something but the function itself knows them: TypeScript's types.
   */
  constructor(modules, { read = lines(0), write = (line) => writeAll(1, line), language = "JavaScript", describe = () => null } = {}) {
    this.#modules = modules;
    this.#read = read;
    this.#write = write;
    this.#language = language;
    this.#describe = describe;
  }

  /** Answers requests until the engine closes the stream. */
  async serve() {
    for (let request = this.#receive(); request !== null; request = this.#receive()) {
      if (request.op === "call") {
        await this.#answer(() => this.#call(request, async (result) => await result));
      } else {
        this.#answerNow(request);
      }
    }
  }

  #receive() {
    const line = this.#read();
    return line === null ? null : JSON.parse(line);
  }

  // The code under test may have printed without ending its line; a message starts at its own mark.
  #send(message) {
    this.#write(`${RECORD}${JSON.stringify(message)}\n`);
  }

  async #answer(work) {
    let answer;
    try {
      answer = await work();
    } catch (fault) {
      answer = failure(fault);
    }
    this.#send(answer);
  }

  /** Answers a request made while a function the claim passed runs, when nothing can be awaited. */
  #answerNow(request) {
    let answer;
    try {
      answer = request.op === "call" ? this.#callNow(request) : this.#do(request);
    } catch (fault) {
      answer = failure(fault);
    }
    this.#send(answer);
  }

  #do(request) {
    switch (request.op) {
      case "hello":
        return { hello: { protocol: PROTOCOL, language: this.#language, comments: COMMENTS } };
      case "bind":
        return { bound: this.#bind(request.member)?.signatures ?? [] };
      case "show":
        return { value: this.#encode(this.#decode(request.object)) };
      case "equal":
        return { value: same(this.#decode(request.left), this.#decode(request.right)) };
      case "reset":
        this.#held.clear();
        this.#thrown = null;
        return { value: null };
      default:
        return { error: `there is no op '${request.op}'` };
    }
  }

  async #call(request, settle) {
    const values = request.arguments.map((value) => this.#decode(value));
    try {
      return { value: this.#encode(await settle(this.#bind(request.member).call(values))) };
    } catch (thrown) {
      return this.#threw(thrown);
    }
  }

  #callNow(request) {
    const values = request.arguments.map((value) => this.#decode(value));
    try {
      const result = this.#bind(request.member).call(values);
      if (typeof result?.then === "function") throw new Unfit(`${request.member} is async, and a lambda can't await it; claim it by itself`);
      return { value: this.#encode(result) };
    } catch (thrown) {
      return this.#threw(thrown);
    }
  }

  #threw(thrown) {
    if (thrown instanceof Unfit) throw thrown;
    this.#thrown = { thrown, threw: describeThrown(thrown) };
    return { threw: this.#thrown.threw };
  }

  #invoke(id, values) {
    this.#send({ op: "invoke", function: id, arguments: values.map((value) => this.#encode(value)) });
    for (let message = this.#receive(); message !== null; message = this.#receive()) {
      if (message.op) {
        this.#answerNow(message);
      } else if (message.threw) {
        // Its own error, when it was thrown here, so the code under test can catch it.
        throw isDeepStrictEqual(this.#thrown?.threw, message.threw) ? this.#thrown.thrown : new CallbackThrew(message.threw.types, message.threw.message);
      } else {
        return this.#decode(message.value);
      }
    }
    return process.exit(1);
  }

  #encode(value) {
    return encode(value, (object) => {
      const id = `o${++this.#made}`;
      this.#held.set(id, object);
      return { id, type: typeof object === "function" ? "function value" : (object.constructor?.name || "Object") };
    });
  }

  #decode(json) {
    return decode(json, (id) => (...values) => this.#invoke(id, values), (id) => this.#held.get(id));
  }

  #bind(name) {
    if (!this.#members.has(name)) this.#members.set(name, this.#member(name.split(".")));
    return this.#members.get(name);
  }

  /** The member a path names: from an export of a module served, or from the module's own name. */
  #member(path) {
    for (const module of this.#modules) {
      for (const steps of path[0] === module.name ? [path, path.slice(1)] : [path]) {
        const member = steps.length > 0 && find(module.exports, steps);
        if (member) {
          member.signatures = this.#describe(steps, member) ?? [signature(member, steps)];
          return member;
        }
      }
    }
    return null;
  }
}

/** @returns {Member | null} */
function find(exports, steps) {
  let owner = exports;
  for (const step of steps.slice(0, -1)) {
    owner = own(owner, step);
    if (owner === undefined || owner === null) return null;
  }
  const name = steps.at(-1);
  if (isClass(owner) && !Object.hasOwn(owner, name)) {
    for (let prototype = owner.prototype; prototype && prototype !== Object.prototype; prototype = Object.getPrototypeOf(prototype)) {
      const found = Object.getOwnPropertyDescriptor(prototype, name);
      if (found?.get) return { call: ([self]) => self[name], target: found.get, receiver: true };
      if (typeof found?.value === "function" && name !== "constructor") return { call: ([self, ...values]) => self[name](...values), target: found.value, receiver: true };
    }
  }
  const target = own(owner, name);
  if (target === undefined) return null;
  if (isClass(target)) return { call: (values) => new target(...values), target, receiver: false };
  return { call: typeof target === "function" ? (values) => target.apply(owner === exports ? undefined : owner, values) : () => target, target, receiver: false };
}

/** A property an object has itself or by its class, never one every object has, such as `toString`. */
function own(owner, name) {
  return name in Object(owner) && !(name in Object.prototype) && !(typeof owner === "function" && name in Function.prototype && !Object.hasOwn(owner, name)) ? owner[name] : undefined;
}

function isClass(value) {
  return typeof value === "function" && /^class\b/.test(Function.prototype.toString.call(value));
}

/** A member's signature as its source shows it: names, defaults and a rest parameter, and no types. */
function signature(member, steps) {
  const receiver = member.receiver ? [{ name: "this", type: steps.at(-2) }] : [];
  if (typeof member.target !== "function") return { parameters: [] };
  return { parameters: [...receiver, ...parameters(member.target)], ...(isClass(member.target) ? { result: member.target.name } : {}) };
}

/** @returns {Parameter[]} */
function parameters(target) {
  const source = Function.prototype.toString.call(target);
  // One of the engine's own functions shows no parameters: it takes what it is given.
  if (source.endsWith("{ [native code] }")) return [{ name: "values", variadic: true }];
  if (isClass(target)) {
    const constructor = /\bconstructor\s*\(/.exec(blank(source));
    const parent = Object.getPrototypeOf(target);
    if (!constructor) return parent === Function.prototype ? [] : parameters(parent);
    return listed(source, constructor.index + constructor[0].length - 1);
  }
  const single = /^(?:async\s+)?([\p{L}_$][\p{L}\p{N}_$]*)\s*=>/u.exec(source);
  return single ? [{ name: single[1] }] : listed(source, blank(source).indexOf("("));
}

/** The source with its comments, text and patterns blanked, so a bracket or comma in one is not read as code. */
function blank(source) {
  return source.replace(/\/\*[^]*?\*\/|\/\/.*|"(?:\\[^]|[^"\\])*"|'(?:\\[^]|[^'\\])*'|`(?:\\[^]|[^`\\])*`/g, (text) => " ".repeat(text.length));
}

/** The parameters in the brackets that open at `open`. */
function listed(source, open) {
  const code = blank(source);
  const found = [];
  let depth = 0;
  let start = open + 1;
  for (let at = open; at < code.length; at++) {
    if ("([{".includes(code[at])) depth++;
    if (")]}".includes(code[at])) depth--;
    if (depth === 0 || (depth === 1 && code[at] === ",")) {
      const text = code.slice(start, at).trim();
      const name = /^(\.\.\.)?\s*([\p{L}_$][\p{L}\p{N}_$]*)/u.exec(text);
      if (text) found.push({ name: name?.[2] ?? `argument${found.length + 1}`, optional: !name?.[1] && /^[^=]*=(?!>)|^\{.*\}\s*=/s.test(text), variadic: Boolean(name?.[1]) });
      start = at + 1;
      if (depth === 0) break;
    }
  }
  return found;
}

function same(left, right) {
  return typeof left?.equals === "function" ? Boolean(left.equals(right)) : isDeepStrictEqual(left, right);
}

/** The names `throws` may use: the error's class and those it extends, and the name it gives itself. */
function describeThrown(thrown) {
  if (thrown instanceof CallbackThrew) return { types: thrown.types, message: thrown.message };
  if (!(thrown instanceof Object)) return { types: [thrown === null ? "null" : typeof thrown], message: String(thrown) };
  const types = [];
  for (let prototype = Object.getPrototypeOf(thrown); prototype && prototype !== Object.prototype; prototype = Object.getPrototypeOf(prototype)) types.push(prototype.constructor.name);
  if (typeof thrown.name === "string" && !types.includes(thrown.name)) types.push(thrown.name);
  return { types: types.length > 0 ? types : ["Object"], message: String(thrown.message ?? "") };
}

function failure(fault) {
  return fault instanceof Unfit ? { refused: fault.message } : { error: String(fault) };
}

/** Reads a descriptor a line at a time, and blocks: a function the claim passed must answer before it returns. */
export function lines(descriptor) {
  const chunk = Buffer.alloc(65536);
  let held = Buffer.alloc(0);
  return () => {
    for (let end = held.indexOf(10); ; end = held.indexOf(10)) {
      if (end >= 0) {
        const line = held.toString("utf8", 0, end);
        held = held.subarray(end + 1);
        return line;
      }
      const count = retry(() => readSync(descriptor, chunk));
      if (count === 0) return null;
      held = Buffer.concat([held, chunk.subarray(0, count)]);
    }
  };
}

function writeAll(descriptor, text) {
  const bytes = Buffer.from(text);
  for (let at = 0; at < bytes.length; ) at += retry(() => writeSync(descriptor, bytes, at));
}

/** Waits for a descriptor that is not ready, as a pipe Node has made non-blocking may be. */
function retry(work) {
  for (;;) {
    try {
      return work();
    } catch (error) {
      if (error.code === "EOF") return 0;
      if (error.code !== "EAGAIN") throw error;
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 1);
    }
  }
}

/** Imports each module a command names: a file's path, or a package's name. */
export async function load(names) {
  return Promise.all(names.map(async (name) => {
    const path = /^[./]|\.[cm]?[jt]s$/.test(name);
    const exports = await import(path ? pathToFileURL(resolve(name)).href : name);
    // A CommonJS module's exports are its default.
    return { name: path ? basename(name, extname(name)) : name, path: path ? resolve(name) : null, exports: "default" in exports ? { ...Object(exports.default), ...exports } : exports };
  }));
}
