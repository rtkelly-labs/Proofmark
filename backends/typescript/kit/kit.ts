// The conformance kit's library in TypeScript: what backends/conformance claims.

export class DivideByZero extends Error {}

export class Point {
  readonly x: number;
  readonly y: number;

  constructor(x: number, y: number) {
    this.x = x;
    this.y = y;
  }

  translate(dx: number, dy: number): Point {
    return new Point(this.x + dx, this.y + dy);
  }
}

export class Counter {
  count: number;

  constructor(count: number) {
    this.count = count;
  }

  increment(): number {
    return ++this.count;
  }
}

function describe(value: number): "int";
function describe(value: string): "string";
function describe(value: number | string): string {
  return typeof value === "number" ? "int" : "string";
}

export const Kit = {
  version: "1.0",
  echo: (value: unknown): unknown => value,
  add: (a: number, b: number): number => a + b,
  scale: (x: number, by = 2): number => x * by,
  join: (separator: string, ...parts: string[]): string => parts.join(separator),
  describe,
  divide(a: number, b: number): number {
    if (b === 0) throw new DivideByZero(`${a} / 0`);
    return Math.trunc(a / b);
  },
  split: (text: string, separator = ","): string[] => text.split(separator),
  tally: (words: string[]): Map<string, number> => words.reduce((counts, word) => counts.set(word, (counts.get(word) ?? 0) + 1), new Map<string, number>()),
  apply: (x: number, f: (x: number) => number): number => f(x),
  combine: (x: number, y: number, f: (x: number, y: number) => number): number => f(x, y),
  map: (items: number[], f: (item: number) => number): number[] => items.map((item) => f(item)),
  each: (items: number[], visit: (item: number) => void): void => items.forEach((item) => visit(item)),
  orElse: (value: number | null, fallback: () => number): number => value ?? fallback(),
  shout(text: string): string {
    console.log(text);
    process.stdout.write(text);
    return text.toUpperCase();
  },
  exit: (code: number): never => process.exit(code),
  sleep: async (milliseconds: number): Promise<number> => {
    await new Promise((done) => setTimeout(done, milliseconds));
    return milliseconds;
  },
};
