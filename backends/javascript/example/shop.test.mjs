import { test } from "node:test";
import { claims } from "proofmark";

claims(test, ["../example/shop.claims"], ["example/shop.mjs"]);
