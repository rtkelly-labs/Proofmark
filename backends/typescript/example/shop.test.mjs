import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { claims } from "proofmark";

const backend = [process.execPath, fileURLToPath(new URL("../main.mjs", import.meta.url))];
claims(test, ["../example/shop.claims"], ["example/shop.ts"], { backend });
