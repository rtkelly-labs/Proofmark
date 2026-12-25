#!/usr/bin/env node
// `node main.mjs <file.ts>...`: the backend process `proofmark run` starts.

import { Backend, load } from "proofmark/backend";
import { describe } from "./types.mjs";

const names = process.argv.slice(2);
if (names.length === 0) {
  console.error("usage: proofmark run <claims> -- node main.mjs <file.ts>...");
  process.exit(2);
}
const modules = await load(names);
await new Backend(modules, { language: "TypeScript", describe: describe(modules.map((module) => module.path).filter(Boolean)) }).serve();
process.exit(0);
