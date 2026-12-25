// The conformance kit's library in JavaScript: what backends/conformance claims.

export class DivideByZero extends Error {}

export class Point {
  constructor(x, y) {
    this.x = x;
    this.y = y;
  }

  translate(dx, dy) {
    return new Point(this.x + dx, this.y + dy);
  }
}

export class Counter {
  constructor(count) {
    this.count = count;
  }

  increment() {
    return ++this.count;
  }
}

/** JavaScript checks no types, so a member that needs one checks its own. */
const whole = (name, value) => {
  if (!Number.isInteger(value)) throw new TypeError(`${name} is no whole number`);
  return value;
};

export const Kit = {
  version: "1.0",
  echo: (value) => value,
  add: (a, b) => whole("a", a) + whole("b", b),
  scale: (x, by = 2) => x * by,
  join: (separator, ...parts) => parts.join(separator),
  describe: (value) => (typeof value === "number" ? "int" : "string"),
  divide(a, b) {
    if (b === 0) throw new DivideByZero(`${a} / 0`);
    return Math.trunc(a / b);
  },
  split: (text, separator = ",") => text.split(separator),
  tally: (words) => words.reduce((counts, word) => counts.set(word, (counts.get(word) ?? 0) + 1), new Map()),
  apply: (x, f) => f(x),
  combine: (x, y, f) => f(x, y),
  map: (items, f) => items.map((item) => f(item)),
  each: (items, visit) => items.forEach((item) => visit(item)),
  orElse: (value, fallback) => value ?? fallback(),
  shout(text) {
    console.log(text);
    process.stdout.write(text);
    return text.toUpperCase();
  },
  exit: (code) => process.exit(code),
  sleep: async (milliseconds) => {
    await new Promise((done) => setTimeout(done, milliseconds));
    return milliseconds;
  },
};
