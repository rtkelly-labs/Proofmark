// The runner over claims that hold, that don't, and that can't be run.

import assert from "node:assert/strict";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { claims, run } from "proofmark";

const cwd = mkdtempSync(join(tmpdir(), "proofmark-"));
test.after(() => rmSync(cwd, { recursive: true }));
writeFileSync(join(cwd, "shop.mjs"), "export const price = (name) => { console.log('looking up', name); return { tea: 250 }[name]; };\n");

function made(text) {
  writeFileSync(join(cwd, "shop.claims"), text);
  const tests = [];
  claims((name, body) => tests.push({ name, body }), ["shop.claims"], ["./shop.mjs"], { cwd });
  return tests;
}

test("each claim is a test that fails when the claim does", () => {
  const [holds, fails, refused] = made('price\n    "tea" -- price() --> 250\n    "tea" -- price() --> 300\n    "tea" -- cost() --> 250\n');
  assert.equal(holds.name, 'shop.claims:2 "tea" -- price() --> 250');
  holds.body();
  assert.throws(fails.body, /shop\.claims:3:5 PM0501 .* it gave 250/);
  assert.throws(refused.body, /shop\.claims:4:5 PM1004 .* has no member 'cost'/);
});

test("a file with no claims is an error", () => {
  assert.throws(() => made("# Nothing yet.\n"), /shop\.claims has no claims/);
});

test("a run that can't start is an error", () => {
  assert.throws(() => run(["missing.claims"], ["./shop.mjs"], { cwd }), /failed with exit code 2/);
});
