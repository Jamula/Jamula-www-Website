import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";

const read = (path) => readFileSync(new URL(path, import.meta.url), "utf8");

test("redirect table preserves both HTTPS temporary redirects", () => {
  const rules = read("./public/_redirects")
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith("#"));
  assert.deepEqual(rules, [
    "/spellbook https://spellbook-ag4.pages.dev/ 302",
    "/singapore https://singapore-trip-december-2026.cyrusj.chatgpt.site/ 302",
  ]);
});

test("public index does not advertise the private trip or load scripts", () => {
  const html = read("./public/index.html");
  assert.match(html, /<meta name="robots" content="noindex,nofollow">/);
  assert.doesNotMatch(html, /singapore|<script\b/i);
  assert.deepEqual(
    [...html.matchAll(/\b(?:href|src)="([^"]+)"/gi)].map((match) => match[1]),
    ["/spellbook"],
  );
});

test("static output excludes documentation and tests", () => {
  assert.deepEqual(readdirSync(new URL("./public/", import.meta.url)).sort(), [
    "_redirects",
    "index.html",
  ]);
});
