// Runs claims from JavaScript: starts `proofmark run` over a backend, and gives each claim as a node:test test.

import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";

/**
 * @typedef {{ file: string, line: number, column: number, member: string, claim: string, outcome: "passed" | "failed" | "refused", code: string | null, message: string | null }} ClaimResult
 */

/**
 * Runs the claims of some files against some modules. `PROOFMARK` names the engine when it is not on the path.
 * @param {string[]} paths
 * @param {string[]} modules
 * @param {{ cwd?: string, backend?: string[] }} [options]
 * @returns {ClaimResult[]}
 */
export function run(paths, modules, { cwd, backend = [process.execPath, fileURLToPath(new URL("./main.mjs", import.meta.url))] } = {}) {
  const done = spawnSync(process.env.PROOFMARK ?? "proofmark", ["run", ...paths, "--format", "json", "--", ...backend, ...modules], { cwd, encoding: "utf8", maxBuffer: 2 ** 30, stdio: ["ignore", "pipe", "inherit"] });
  if (done.error) throw new Error("the proofmark command did not run; put it on the path, or set PROOFMARK to it", { cause: done.error });
  if (done.status !== 0 && done.status !== 1) throw new Error(`proofmark run failed with exit code ${done.status}`);
  return JSON.parse(done.stdout).claims;
}

/**
 * Makes a test of each claim: `claims(test, ["claims"], ["./shop.mjs"])`, with node:test's `test`, or Vitest's or Jest's.
 * @param {(name: string, body: () => void) => unknown} test
 * @param {string[]} paths
 * @param {string[]} modules
 * @param {Parameters<typeof run>[2]} [options]
 */
export function claims(test, paths, modules, options) {
  const results = run(paths, modules, options);
  if (results.length === 0) throw new Error(`${paths.join(", ")} has no claims`);
  for (const result of results) {
    test(`${result.file}:${result.line} ${result.claim}`, () => {
      if (result.outcome !== "passed") throw new Error(`${result.file}:${result.line}:${result.column} ${result.code} ${result.message}`);
    });
  }
}
