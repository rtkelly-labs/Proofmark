#!/usr/bin/env node
// `node main.mjs <module or file>...`: the backend process `proofmark run` starts.

import { Backend, load } from "./backend.mjs";

const names = process.argv.slice(2);
if (names.length === 0) {
  console.error("usage: proofmark run <claims> -- node main.mjs <module or file>...");
  process.exit(2);
}
await new Backend(await load(names)).serve();
process.exit(0);
