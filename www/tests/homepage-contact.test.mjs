import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";

const INQUIRY_EMAIL_PATTERN = /^[a-z0-9._%+-]+@jamula\.net$/;
const escapeRegex = (value) => value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

const [html, rawManifest] = await Promise.all([
  readFile(new URL("../dist/index.html", import.meta.url), "utf8"),
  readFile(new URL("../src/content/publication-manifest.json", import.meta.url), "utf8"),
]);
const manifest = JSON.parse(rawManifest);

test("publication manifest approves a strict @jamula.net inquiry address in parity with baseline body", () => {
  assert.equal(manifest.ownerApproval?.status, "approved");
  assert.equal(typeof manifest.baseline?.inquiryEmail, "string");
  assert.match(manifest.baseline.inquiryEmail, INQUIRY_EMAIL_PATTERN);
  assert.equal(typeof manifest.baseline?.operatorName, "string");
  assert.ok(manifest.baseline.operatorName.trim().length > 0);
  assert.ok(
    manifest.baseline.body?.includes(`Direct inquiry: ${manifest.baseline.inquiryEmail}.`),
    "manifest baseline.body must match manifest baseline.inquiryEmail"
  );
});

test("homepage publishes only the approved contact link and exact label", () => {
  const inquiryEmail = manifest.baseline.inquiryEmail;
  const links = [...html.matchAll(/<a\b([^>]*)>(.*?)<\/a>/gs)];
  const contactLinks = links.filter(([, attributes]) =>
    /\bhref=["'](?:mailto:|tel:)/i.test(attributes)
  );
  assert.equal(contactLinks.length, 1);
  const [, attributes, label] = contactLinks[0];
  assert.match(attributes, new RegExp(`\\bhref="mailto:${escapeRegex(inquiryEmail)}"`));
  assert.match(attributes, /\bdata-analytics-contact\b/);
  assert.equal(label, `Contact ${manifest.baseline.operatorName}`);
  assert.doesNotMatch(attributes, /\b(?:aria-label|aria-hidden|tabindex|target)=/);
  assert.doesNotMatch(html, /<form\b/i);
});

test("homepage provides a visible copyable address when no mail app opens", () => {
  const inquiryEmail = manifest.baseline.inquiryEmail;
  assert.match(
    html,
    new RegExp(
      `If the email link does not open your mail app, copy this address:\\s+<span\\b[^>]*class="next__email"[^>]*>${escapeRegex(inquiryEmail)}<\\/span>`
    )
  );
  assert.doesNotMatch(
    html.match(/<span\b[^>]*class="next__email"[^>]*>/)?.[0] ?? "",
    /\b(?:hidden\b|aria-hidden=|style=)/i
  );
});
