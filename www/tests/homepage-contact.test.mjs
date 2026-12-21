import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { parse } from "parse5";

const INQUIRY_EMAIL_PATTERN = /^[a-z0-9._%+-]+@jamula\.net$/;
const PRE_CUTOVER_INQUIRY_EMAIL = "spam@jamula.net";
const APPROVED_FOUNDER_IDENTIFICATION = "Cyrus Jamula founded Jamula.";
const NON_RENDERED_TAGS = new Set(["head", "title", "script", "style", "noscript", "template"]);
const FOUNDER_PROFILE_DOMAINS = ["github.com", "linkedin.com"];

const [html, techHtml, rawManifest] = await Promise.all([
  readFile(new URL("../dist/index.html", import.meta.url), "utf8"),
  readFile(new URL("../dist/tech/index.html", import.meta.url), "utf8"),
  readFile(new URL("../src/content/publication-manifest.json", import.meta.url), "utf8"),
]);
const manifest = JSON.parse(rawManifest);

function attrsOf(node) {
  return Object.fromEntries((node.attrs ?? []).map(({ name, value }) => [name, value]));
}

function isFounderProfileHost(hostname) {
  const normalizedHostname = hostname.endsWith(".") ? hostname.slice(0, -1) : hostname;
  return FOUNDER_PROFILE_DOMAINS.some(
    (domain) => normalizedHostname === domain || normalizedHostname.endsWith(`.${domain}`)
  );
}

function hasHiddenOrStyleAttr(attrs) {
  return "hidden" in attrs || "aria-hidden" in attrs || "style" in attrs;
}

function renderedText(node) {
  if (!node) return "";
  if (node.nodeName === "#text") return node.value ?? "";
  if (!node.tagName) return (node.childNodes ?? []).map(renderedText).join("");
  if (NON_RENDERED_TAGS.has(node.tagName)) return "";
  const attrs = attrsOf(node);
  if ("hidden" in attrs || attrs["aria-hidden"]?.toLowerCase() === "true") return "";
  return (node.childNodes ?? []).map(renderedText).join("");
}

function collectRenderedElements(documentHtml) {
  const elements = [];
  function walk(node, ancestors = [], parent = null) {
    if (!node) return;
    if (node.tagName) {
      if (NON_RENDERED_TAGS.has(node.tagName)) return;
      const entry = { node, tag: node.tagName, attrs: attrsOf(node), ancestors, parent };
      elements.push(entry);
      const nextAncestors = [...ancestors, entry];
      for (const child of node.childNodes ?? []) walk(child, nextAncestors, entry);
      return;
    }
    for (const child of node.childNodes ?? []) walk(child, ancestors, parent);
  }
  walk(parse(documentHtml));
  return elements;
}

const renderedElements = collectRenderedElements(html);
const normalizedPageText = renderedText(parse(html)).replace(/\s+/g, " ").trim();

test("publication manifest approves a strict @jamula.net inquiry address bound to ownerApproval", () => {
  assert.equal(manifest.ownerApproval?.status, "approved");
  assert.equal(typeof manifest.ownerApproval?.approver, "string");
  assert.ok(manifest.ownerApproval.approver.trim().length > 0);
  assert.equal(typeof manifest.ownerApproval?.scope, "string");
  assert.ok(manifest.ownerApproval.scope.trim().length > 0);
  assert.equal(typeof manifest.baseline?.inquiryEmail, "string");
  assert.match(manifest.baseline.inquiryEmail, INQUIRY_EMAIL_PATTERN);
  if (manifest.baseline.inquiryEmail !== PRE_CUTOVER_INQUIRY_EMAIL) {
    assert.doesNotMatch(
      manifest.ownerApproval.scope,
      /does not authorize[^.]*contact-address changes/i,
      "changing inquiryEmail requires lifting the contact-address exclusion in ownerApproval.scope"
    );
    assert.ok(
      manifest.ownerApproval.scope.includes(manifest.baseline.inquiryEmail),
      "ownerApproval.scope must explicitly authorize the new inquiryEmail"
    );
  }
  assert.equal(typeof manifest.baseline?.operatorName, "string");
  assert.ok(manifest.baseline.operatorName.trim().length > 0);
  assert.ok(
    manifest.baseline.body?.includes(`Direct inquiry: ${manifest.baseline.inquiryEmail}.`),
    "manifest baseline.body must match manifest baseline.inquiryEmail"
  );
});

test("homepage publishes only the approved contact link and exact label", () => {
  const inquiryEmail = manifest.baseline.inquiryEmail;
  assert.equal(
    renderedElements.filter((entry) => entry.tag === "form").length,
    0,
    "homepage must not render a <form> element"
  );
  const contactLinks = renderedElements.filter(
    (entry) => entry.tag === "a" && /^(?:mailto:|tel:)/i.test(entry.attrs.href ?? "")
  );
  assert.equal(contactLinks.length, 1);
  const [link] = contactLinks;
  assert.equal(link.attrs.href, `mailto:${inquiryEmail}`);
  assert.equal(link.attrs.id, "contact");
  assert.ok("data-analytics-contact" in link.attrs);
  assert.equal(renderedText(link.node).trim(), `Contact ${manifest.baseline.operatorName}`);
  for (const forbidden of ["aria-label", "aria-hidden", "tabindex", "target", "hidden", "style"]) {
    assert.equal(forbidden in link.attrs, false, `unexpected ${forbidden} on contact link`);
  }
  assert.equal(
    link.ancestors.some((ancestor) => hasHiddenOrStyleAttr(ancestor.attrs)),
    false
  );
});

test("homepage primary navigation reaches the inquiry target with the existing approved label", () => {
  const navigation = renderedElements.find(
    (entry) => entry.tag === "nav" && entry.attrs["aria-label"] === "Primary navigation"
  );
  assert.ok(navigation);
  const links = renderedElements.filter(
    (entry) =>
      entry.tag === "a" &&
      entry.ancestors.some((ancestor) => ancestor === navigation) &&
      entry.attrs.href === "/#contact"
  );
  assert.equal(links.length, 1);
  assert.equal(renderedText(links[0].node).trim(), `Contact ${manifest.baseline.operatorName}`);
  assert.equal(renderedElements.filter((entry) => entry.attrs.id === "contact").length, 1);
  const [contact] = renderedElements.filter((entry) => entry.attrs.id === "contact");
  assert.equal(contact.tag, "a");
  assert.equal(contact.attrs.href, `mailto:${manifest.baseline.inquiryEmail}`);
});

test("technical pages reuse the approved contact label in primary navigation", () => {
  const techElements = collectRenderedElements(techHtml);
  const navigation = techElements.find(
    (entry) => entry.tag === "nav" && entry.attrs["aria-label"] === "Primary navigation"
  );
  assert.ok(navigation);
  const links = techElements.filter(
    (entry) =>
      entry.tag === "a" &&
      entry.ancestors.some((ancestor) => ancestor === navigation) &&
      entry.attrs.href === "/#contact"
  );
  assert.equal(links.length, 1);
  assert.equal(renderedText(links[0].node).trim(), `Contact ${manifest.baseline.operatorName}`);
});

test("homepage provides a visible copyable address when no mail app opens", () => {
  const inquiryEmail = manifest.baseline.inquiryEmail;
  const fallbackSpans = renderedElements.filter(
    (entry) =>
      entry.tag === "span" && (entry.attrs.class ?? "").split(/\s+/).includes("next__email")
  );
  assert.equal(fallbackSpans.length, 1);
  const [span] = fallbackSpans;
  assert.equal(renderedText(span.node), inquiryEmail);
  assert.equal(hasHiddenOrStyleAttr(span.attrs), false);
  assert.equal(
    span.ancestors.some((ancestor) => hasHiddenOrStyleAttr(ancestor.attrs)),
    false
  );
  assert.equal(
    renderedText(span.parent?.node).replace(/\s+/g, " ").trim(),
    `If the email link does not open your mail app, copy this address: ${inquiryEmail}`
  );
});

test("homepage keeps unapproved buyer-trust claims outside the rendered page", () => {
  assert.match(normalizedPageText, /AI strategy/i);
  assert.doesNotMatch(
    normalizedPageText,
    /Jamula brings deep Microsoft and Azure expertise to client work\./i
  );
  assert.doesNotMatch(normalizedPageText, /where we['’]re deepest/i);

  const aboutSections = renderedElements.filter(
    (entry) => entry.tag === "section" && entry.attrs.id === "about"
  );
  assert.equal(aboutSections.length, 1, "homepage must retain exactly one #about section");
  const [aboutSection] = aboutSections;
  const aboutBodies = renderedElements.filter(
    (entry) =>
      entry.tag === "div" &&
      (entry.attrs.class ?? "").split(/\s+/).includes("passage__body") &&
      entry.ancestors.some((ancestor) => ancestor === aboutSection)
  );
  assert.equal(aboutBodies.length, 1);
  const [aboutBody] = aboutBodies;
  assert.equal(
    renderedText(aboutBody.node).replace(/\s+/g, " ").trim(),
    APPROVED_FOUNDER_IDENTIFICATION
  );

  const aboutProfileLinks = renderedElements.filter(
    (entry) =>
      entry.tag === "a" &&
      entry.ancestors.some((ancestor) => ancestor === aboutSection) &&
      isFounderProfileHost(
        new URL(entry.attrs.href ?? "", "https://jamula.net").hostname.toLowerCase()
      )
  );
  assert.deepEqual(aboutProfileLinks, []);
});

test("founder profile host detection includes approved subdomains but excludes lookalikes", () => {
  for (const hostname of [
    "github.com",
    "gist.github.com",
    "github.com.",
    "linkedin.com",
    "uk.linkedin.com",
    "linkedin.com.",
  ]) {
    assert.equal(isFounderProfileHost(hostname), true, `${hostname} must be detected`);
  }
  for (const hostname of [
    "github.com.evil.example",
    "notlinkedin.com",
    "linkedin.com.example",
    "linkedin.com.example.",
  ]) {
    assert.equal(isFounderProfileHost(hostname), false, `${hostname} must not be detected`);
  }
});
