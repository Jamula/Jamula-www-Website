import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdir, mkdtemp, readFile, rm, symlink, writeFile } from "node:fs/promises";
import module from "node:module";
import { tmpdir } from "node:os";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { test } from "node:test";
import astroConfig from "../astro.config.ts";
import {
  DEFAULT_MANIFEST_PATH,
  MAX_ENTRY_BYTES,
  computeNormalizedSha256,
  loadApprovedPublicationManifest,
  renderLlmsFullTxt,
  renderLlmsTxt,
  resolveDefaultManifestPath,
  selectApprovedCollectionNotes,
} from "../src/lib/publication-manifest.ts";

let mockTechCollection = [];
module.registerHooks({
  resolve(specifier, context, nextResolve) {
    if (specifier === "astro:content") {
      return { url: "jamula-mock:astro-content", shortCircuit: true };
    }
    return nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    if (url === "jamula-mock:astro-content") {
      return {
        format: "module",
        shortCircuit: true,
        source: [
          "export const defineCollection = (config) => config;",
          "export const getCollection = async (name) => globalThis.__jamulaGetCollection(name);",
        ].join("\n"),
      };
    }
    return nextLoad(url, context);
  },
});
globalThis.__jamulaGetCollection = (name) => {
  assert.equal(name, "tech");
  return [...mockTechCollection];
};

async function createTempManifestFixture(mutator) {
  const dir = await mkdtemp(path.join(tmpdir(), "jamula-manifest-test-"));
  const techDir = path.join(dir, "tech");
  await mkdir(techDir, { recursive: true });
  const baseManifest = JSON.parse(await readFile(DEFAULT_MANIFEST_PATH, "utf8"));
  const approvedNoteRaw = await readFile(
    new URL("../src/content/tech/evidence-gated-static-delivery.md", import.meta.url),
    "utf8"
  );
  await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), approvedNoteRaw, "utf8");
  const manifestPath = path.join(dir, "publication-manifest.json");
  if (mutator) {
    await mutator({ dir, techDir, manifest: baseManifest, manifestPath });
  }
  await writeFile(manifestPath, JSON.stringify(baseManifest, null, 2), "utf8");
  return { dir, techDir, manifestPath };
}

test("Astro config keeps the canonical static-site build settings", () => {
  assert.equal(astroConfig.site, "https://jamula.net");
  assert.equal(astroConfig.output, "static");
  assert.equal(astroConfig.build.inlineStylesheets, "auto");
  assert.equal(astroConfig.vite.build.sourcemap, false);
});

test("sitemap omits Azure auth, API, and unapproved /tech/ routes while retaining approved public pages", async () => {
  const sitemap = astroConfig.integrations.find(
    (integration) => integration.name === "@astrojs/sitemap"
  );
  assert.ok(sitemap);

  const outputDirectory = await mkdtemp(path.join(tmpdir(), "jamula-sitemap-test-"));
  try {
    await sitemap.hooks["astro:config:done"]({
      config: {
        site: astroConfig.site,
        base: "/",
        trailingSlash: "always",
        build: { format: "directory" },
      },
    });
    await sitemap.hooks["astro:routes:resolved"]({ routes: [] });
    await sitemap.hooks["astro:build:done"]({
      dir: pathToFileURL(`${outputDirectory}${path.sep}`),
      pages: [
        "/",
        "/.auth/login",
        "/api/health",
        "/privacy/",
        "/tech/",
        "/tech/evidence-gated-static-delivery/",
        "/tech/unapproved-draft/",
      ].map((pathname) => ({
        pathname,
      })),
      logger: { warn() {}, error() {}, info() {} },
    });

    const sitemapXml = await readFile(path.join(outputDirectory, "sitemap-0.xml"), "utf8");
    const urls = [...sitemapXml.matchAll(/<loc>(.*?)<\/loc>/g)].map(([, url]) => url);
    assert.deepEqual(urls, [
      "https://jamula.net/",
      "https://jamula.net/privacy/",
      "https://jamula.net/tech/",
      "https://jamula.net/tech/evidence-gated-static-delivery/",
    ]);
  } finally {
    await rm(outputDirectory, { recursive: true, force: true });
  }
});

test("content.config.ts validates publishedDate, draft flag, and required tech note metadata", async () => {
  const { collections } = await import("../src/content.config.ts");
  assert.ok(collections.tech);
  const valid = collections.tech.schema.parse({
    title: "Architecture Note",
    description: "Short meta description",
    publishedDate: "2026-11-27",
    summary: "Executive summary",
    draft: false,
  });
  assert.equal(valid.publishedDate, "2026-11-27");
  assert.throws(() =>
    collections.tech.schema.parse({
      title: "",
      description: "Desc",
      publishedDate: "2026/11/27",
      summary: "Summary",
    })
  );
});

test("llms.txt.ts and llms-full.txt.ts serve strictly from the verified publication manifest", async () => {
  const manifest = loadApprovedPublicationManifest();
  mockTechCollection = [
    {
      id: "evidence-gated-static-delivery",
      data: {
        title: manifest.publishedEntries[0].title,
        description: manifest.publishedEntries[0].description,
        publishedDate: manifest.publishedEntries[0].publishedDate,
        summary: manifest.publishedEntries[0].summary,
      },
      body: manifest.publishedEntries[0].body,
    },
    {
      id: "unlisted-private-draft",
      data: {
        title: "Unlisted Secret Draft",
        description: "Secret",
        publishedDate: "2026-12-01",
        summary: "Must never leak",
      },
      body: "Confidential body",
    },
  ];

  const { GET: getLlms } = await import("../src/pages/llms.txt.ts");
  const { GET: getLlmsFull } = await import("../src/pages/llms-full.txt.ts");

  const llmsResponse = await getLlms({});
  assert.equal(llmsResponse.headers.get("Content-Type"), "text/plain; charset=utf-8");
  const llmsBody = await llmsResponse.text();
  assert.ok(llmsBody.includes("evidence-gated-static-delivery"));
  assert.ok(!llmsBody.includes("unlisted-private-draft"));

  const fullResponse = await getLlmsFull({});
  assert.equal(fullResponse.headers.get("Content-Type"), "text/plain; charset=utf-8");
  const fullBody = await fullResponse.text();
  assert.ok(fullBody.includes("Evidence-gated static delivery and zero-inference-cost MCP"));
  assert.ok(!fullBody.includes("Confidential body"));
});

test("resolveDefaultManifestPath locates the manifest from moduleDir, www cwd, repo root cwd, or fallback", () => {
  const wwwDir = path.resolve(path.dirname(DEFAULT_MANIFEST_PATH), "../..");
  const repoRoot = path.resolve(wwwDir, "..");
  const fakeModuleDir = path.join(wwwDir, "dist", ".prerender", "chunks");

  assert.equal(
    resolveDefaultManifestPath(path.join(wwwDir, "src", "lib"), repoRoot),
    DEFAULT_MANIFEST_PATH
  );
  assert.equal(resolveDefaultManifestPath(fakeModuleDir, wwwDir), DEFAULT_MANIFEST_PATH);
  assert.equal(resolveDefaultManifestPath(fakeModuleDir, repoRoot), DEFAULT_MANIFEST_PATH);
  const missingDir = path.join(tmpdir(), "nonexistent-jamula-manifest-dir");
  assert.equal(
    resolveDefaultManifestPath(missingDir, missingDir),
    path.resolve(missingDir, "../content/publication-manifest.json")
  );
});

test("publication manifest excludes drafts and withdrawn entries, sorts deterministically, and renders parity output", async () => {
  const fixture = await createTempManifestFixture(async ({ techDir, manifest }) => {
    const noteA =
      "---\n# comment\ntitle: 'Alpha''s Note'\ndescription: \"Desc \\\"A\\\"\"\npublishedDate: '2026-11-26'\nsummary: >-\n  Folded\n  summary\n---\nAlpha body.";
    const noteB =
      '---\ntitle: "Beta Note"\ndescription: Beta desc\npublishedDate: 2026-11-28\nsummary: |-\n\tLine 1\n\tLine 2\n---\nBeta body.';
    const draftNote =
      '---\ntitle: "Secret Draft"\ndescription: Draft\npublishedDate: 2026-12-01\nsummary: Hidden\ndraft: true\n---\nUnpublished draft body.';
    await writeFile(path.join(techDir, "alpha-note.md"), noteA, "utf8");
    await writeFile(path.join(techDir, "beta-note.md"), noteB, "utf8");
    await writeFile(path.join(techDir, "secret-draft.md"), draftNote, "utf8");
    await writeFile(path.join(techDir, "withdrawn-note.md"), noteA, "utf8");
    await writeFile(path.join(techDir, "unlisted-stray.md"), draftNote, "utf8");

    manifest.entries.push(
      {
        id: "alpha-note",
        kind: "tech-note",
        sourcePath: "tech/alpha-note.md",
        canonicalUrl: "https://jamula.net/tech/alpha-note/",
        status: "published",
        publishedDate: "2026-11-26",
        sha256: computeNormalizedSha256(noteA),
        approval: {
          status: "approved",
          approver: "Cyrus Jamula",
          approvedDate: "2026-11-26",
          provenance: "Fixture approval",
        },
      },
      {
        id: "beta-note",
        kind: "tech-note",
        sourcePath: "tech/beta-note.md",
        canonicalUrl: "https://jamula.net/tech/beta-note/",
        status: "published",
        publishedDate: "2026-11-28",
        sha256: computeNormalizedSha256(noteB),
        approval: {
          status: "approved",
          approver: "Cyrus Jamula",
          approvedDate: "2026-11-28",
          provenance: "Fixture approval",
        },
      },
      {
        id: "secret-draft",
        kind: "tech-note",
        sourcePath: "tech/secret-draft.md",
        canonicalUrl: "https://jamula.net/tech/secret-draft/",
        status: "draft",
        publishedDate: "2026-12-01",
        sha256: computeNormalizedSha256(draftNote),
        approval: {
          status: "pending",
          approver: "Cyrus Jamula",
          approvedDate: "2026-12-01",
          provenance: "Draft fixture",
        },
      },
      {
        id: "withdrawn-note",
        kind: "tech-note",
        sourcePath: "tech/withdrawn-note.md",
        canonicalUrl: "https://jamula.net/tech/withdrawn-note/",
        status: "withdrawn",
        publishedDate: "2026-11-26",
        sha256: computeNormalizedSha256(noteA),
        approval: {
          status: "revoked",
          approver: "Cyrus Jamula",
          approvedDate: "2026-12-02",
          provenance: "Withdrawn fixture",
        },
      }
    );
  });

  try {
    const verified = loadApprovedPublicationManifest(fixture.manifestPath);
    assert.deepEqual(
      verified.publishedEntries.map((entry) => entry.id),
      ["beta-note", "alpha-note", "evidence-gated-static-delivery"]
    );
    assert.deepEqual(verified.excludedEntryIds, ["secret-draft", "withdrawn-note"]);
    assert.equal(verified.publishedEntries[1].title, "Alpha's Note");
    assert.equal(verified.publishedEntries[1].description, 'Desc "A"');
    assert.equal(verified.publishedEntries[1].summary, "Folded summary");
    assert.equal(verified.publishedEntries[0].summary, "Line 1\nLine 2");

    const selected = selectApprovedCollectionNotes(
      [
        { id: "unlisted-stray" },
        { id: "secret-draft" },
        { id: "evidence-gated-static-delivery" },
        { id: "alpha-note" },
        { id: "beta-note" },
      ],
      verified
    );
    assert.deepEqual(
      selected.map((item) => item.id),
      ["beta-note", "alpha-note", "evidence-gated-static-delivery"]
    );
    assert.throws(
      () => selectApprovedCollectionNotes([{ id: "beta-note" }], verified),
      /missing from Astro collection/
    );

    const llms = renderLlmsTxt(verified);
    const llmsFull = renderLlmsFullTxt(verified);
    assert.ok(llms.indexOf("Beta Note") < llms.indexOf("Alpha's Note"));
    assert.ok(!llms.includes("secret-draft") && !llms.includes("withdrawn-note"));
    assert.ok(llmsFull.includes("Beta body.") && !llmsFull.includes("Unpublished draft body."));

    // Withdrawal/rebuild verification: withdrawing beta-note removes it from outputs on reload.
    const rawManifest = JSON.parse(await readFile(fixture.manifestPath, "utf8"));
    rawManifest.entries.find((e) => e.id === "beta-note").status = "withdrawn";
    await writeFile(fixture.manifestPath, JSON.stringify(rawManifest, null, 2), "utf8");
    const rebuilt = loadApprovedPublicationManifest(fixture.manifestPath);
    assert.deepEqual(
      rebuilt.publishedEntries.map((entry) => entry.id),
      ["alpha-note", "evidence-gated-static-delivery"]
    );
    assert.ok(!renderLlmsTxt(rebuilt).includes("beta-note"));
  } finally {
    await rm(fixture.dir, { recursive: true, force: true });
  }
});

test("publication manifest fails closed on altered files, missing files, unapproved entries, symlinks, and malformed input", async () => {
  const cases = [
    [
      "altered file digest mismatch",
      async ({ techDir }) => {
        await writeFile(
          path.join(techDir, "evidence-gated-static-delivery.md"),
          '---\ntitle: "Tampered"\ndescription: "Tampered"\npublishedDate: "2026-11-26"\nsummary: "Tampered"\n---\nTampered body.',
          "utf8"
        );
      },
      /failed SHA-256 digest verification/,
    ],
    [
      "removed published file",
      async ({ techDir }) => {
        await rm(path.join(techDir, "evidence-gated-static-delivery.md"));
      },
      /ENOENT/,
    ],
    [
      "missing owner approval",
      async ({ manifest }) => {
        manifest.ownerApproval.status = "pending";
      },
      /lacks explicit owner approval/,
    ],
    [
      "published entry without approval",
      async ({ manifest }) => {
        manifest.entries[0].approval.status = "pending";
      },
      /marked published without explicit approval/,
    ],
    [
      "frontmatter draft flag on published entry",
      async ({ techDir, manifest }) => {
        const draftBody =
          '---\ntitle: "Draft"\ndescription: "Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\ndraft: true\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), draftBody, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(draftBody);
      },
      /flagged draft in Markdown frontmatter/,
    ],
    [
      "frontmatter draft true with inline YAML comment",
      async ({ techDir, manifest }) => {
        const draftBody =
          '---\ntitle: "Draft" # title comment\ndescription: \'Desc\' # desc comment\npublishedDate: "2026-11-26"\nsummary: "Sum"\ndraft: true # awaiting review\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), draftBody, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(draftBody);
      },
      /flagged draft in Markdown frontmatter/,
    ],
    [
      "frontmatter unsupported draft value",
      async ({ techDir, manifest }) => {
        const badDraft =
          '---\ntitle: "Draft"\ndescription: "Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\ndraft: yes\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), badDraft, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(badDraft);
      },
      /unsupported draft frontmatter value/,
    ],
    [
      "frontmatter missing description",
      async ({ techDir, manifest }) => {
        const missingDesc =
          '---\ntitle: "No Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\ndraft: false # ready\n---\nBody.';
        await writeFile(
          path.join(techDir, "evidence-gated-static-delivery.md"),
          missingDesc,
          "utf8"
        );
        manifest.entries[0].sha256 = computeNormalizedSha256(missingDesc);
      },
      /frontmatter description/,
    ],
    [
      "frontmatter malformed single-quoted trailing text",
      async ({ techDir, manifest }) => {
        const badQuote =
          "---\ntitle: 'Bad' trailing\ndescription: 'Desc'\npublishedDate: '2026-11-26'\nsummary: 'Sum'\n---\nBody.";
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), badQuote, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(badQuote);
      },
      /malformed frontmatter/,
    ],
    [
      "frontmatter unclosed single quote",
      async ({ techDir, manifest }) => {
        const badQuote =
          "---\ntitle: 'Unclosed\ndescription: 'Desc'\npublishedDate: '2026-11-26'\nsummary: 'Sum'\n---\nBody.";
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), badQuote, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(badQuote);
      },
      /malformed frontmatter/,
    ],
    [
      "frontmatter malformed double-quoted trailing text",
      async ({ techDir, manifest }) => {
        const badQuote =
          '---\ntitle: "Bad" trailing\ndescription: "Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), badQuote, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(badQuote);
      },
      /malformed frontmatter/,
    ],
    [
      "frontmatter unclosed double quote",
      async ({ techDir, manifest }) => {
        const badQuote =
          '---\ntitle: "Unclosed\ndescription: "Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), badQuote, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(badQuote);
      },
      /malformed frontmatter/,
    ],
    [
      "frontmatter publishedDate mismatch",
      async ({ techDir, manifest }) => {
        const mismatch =
          '---\ntitle: "Mismatch"\ndescription: "Desc"\npublishedDate: "2026-11-25"\nsummary: "Sum"\n---\nBody.';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), mismatch, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(mismatch);
      },
      /publishedDate mismatches manifest/,
    ],
    [
      "missing YAML frontmatter",
      async ({ techDir, manifest }) => {
        const plain = "No frontmatter here.";
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), plain, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(plain);
      },
      /missing YAML frontmatter/,
    ],
    [
      "unterminated YAML frontmatter",
      async ({ techDir, manifest }) => {
        const bad = '---\ntitle: "Unclosed"\nBody';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), bad, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(bad);
      },
      /unterminated YAML frontmatter/,
    ],
    [
      "malformed YAML line",
      async ({ techDir, manifest }) => {
        const bad = "---\nnot-a-key-value-line\n---\nBody";
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), bad, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(bad);
      },
      /malformed frontmatter/,
    ],
    [
      "empty Markdown body",
      async ({ techDir, manifest }) => {
        const bad =
          '---\ntitle: "Empty"\ndescription: "Desc"\npublishedDate: "2026-11-26"\nsummary: "Sum"\n---\n   ';
        await writeFile(path.join(techDir, "evidence-gated-static-delivery.md"), bad, "utf8");
        manifest.entries[0].sha256 = computeNormalizedSha256(bad);
      },
      /empty Markdown body/,
    ],
    [
      "oversized published file",
      async ({ techDir }) => {
        await writeFile(
          path.join(techDir, "evidence-gated-static-delivery.md"),
          "x".repeat(MAX_ENTRY_BYTES + 1),
          "utf8"
        );
      },
      /invalid byte length/,
    ],
    [
      "unsupported schemaVersion",
      async ({ manifest }) => {
        manifest.schemaVersion = 2;
      },
      /schemaVersion must be 1/,
    ],
    [
      "invalid baseline canonicalUrl",
      async ({ manifest }) => {
        manifest.baseline.canonicalUrl = "https://jamula.net/sub/";
      },
      /canonicalUrl must equal/,
    ],
    [
      "non-canonical origin URL",
      async ({ manifest }) => {
        manifest.baseline.llmsIndexUrl = "https://evil.example/llms.txt";
      },
      /must use canonical origin/,
    ],
    [
      "empty disciplines",
      async ({ manifest }) => {
        manifest.baseline.disciplines = [];
      },
      /disciplines must be a non-empty array/,
    ],
    [
      "empty discipline highlights",
      async ({ manifest }) => {
        manifest.baseline.disciplines[0].highlights = [];
      },
      /highlights must be a non-empty array/,
    ],
    [
      "empty corePages",
      async ({ manifest }) => {
        manifest.baseline.corePages = [];
      },
      /corePages must be a non-empty array/,
    ],
    [
      "non-array entries",
      async ({ manifest }) => {
        manifest.entries = {};
      },
      /entries must be an array/,
    ],
    [
      "unsafe slug",
      async ({ manifest }) => {
        manifest.entries[0].id = "BAD_SLUG";
      },
      /unsafe, reserved, or duplicate id/,
    ],
    [
      "unsupported kind",
      async ({ manifest }) => {
        manifest.entries[0].kind = "page";
      },
      /unsupported kind/,
    ],
    [
      "mismatched sourcePath",
      async ({ manifest }) => {
        manifest.entries[0].sourcePath = "../outside.md";
      },
      /sourcePath must equal/,
    ],
    [
      "mismatched canonicalUrl",
      async ({ manifest }) => {
        manifest.entries[0].canonicalUrl = "https://jamula.net/tech/other/";
      },
      /canonicalUrl must equal/,
    ],
    [
      "bad sha256",
      async ({ manifest }) => {
        manifest.entries[0].sha256 = "not-a-hash";
      },
      /64 lowercase hex/,
    ],
    [
      "bad status",
      async ({ manifest }) => {
        manifest.entries[0].status = "archived";
      },
      /unsupported publication status/,
    ],
    [
      "bad approval status",
      async ({ manifest }) => {
        manifest.entries[0].approval.status = "inferred";
      },
      /unsupported approval status/,
    ],
    [
      "bad ISO date",
      async ({ manifest }) => {
        manifest.entries[0].publishedDate = "2026/11/26";
      },
      /YYYY-MM-DD/,
    ],
    [
      "empty required string",
      async ({ manifest }) => {
        manifest.manifestVersion = "   ";
      },
      /non-empty string/,
    ],
    [
      "non-object baseline",
      async ({ manifest }) => {
        manifest.baseline = [];
      },
      /must be a JSON object/,
    ],
  ];

  for (const [label, mutate, expectedError] of cases) {
    const fixture = await createTempManifestFixture(mutate);
    try {
      assert.throws(
        () => loadApprovedPublicationManifest(fixture.manifestPath),
        expectedError,
        `expected failure for case: ${label}`
      );
    } finally {
      await rm(fixture.dir, { recursive: true, force: true });
    }
  }

  // Malformed JSON and empty manifest file
  const badDir = await mkdtemp(path.join(tmpdir(), "jamula-manifest-bad-"));
  try {
    const emptyManifest = path.join(badDir, "empty.json");
    await writeFile(emptyManifest, "", "utf8");
    assert.throws(
      () => loadApprovedPublicationManifest(emptyManifest),
      /invalid byte length or file type/
    );

    const badJson = path.join(badDir, "bad.json");
    await writeFile(badJson, "{not json", "utf8");
    assert.throws(() => loadApprovedPublicationManifest(badJson), /malformed JSON/);

    // Explicit trustedRoot escape rejection
    const outsideDir = await mkdtemp(path.join(tmpdir(), "jamula-manifest-outside-"));
    try {
      assert.throws(
        () => loadApprovedPublicationManifest(DEFAULT_MANIFEST_PATH, outsideDir),
        /escapes trusted publication root/
      );
    } finally {
      await rm(outsideDir, { recursive: true, force: true });
    }

    // Symlink/junction rejection on directory and ancestor directory (e.g. www/src)
    const targetDir = path.join(badDir, "target");
    const linkDir = path.join(badDir, "link");
    await mkdir(targetDir, { recursive: true });
    await writeFile(path.join(targetDir, "publication-manifest.json"), "{}", "utf8");

    const realSrc = path.join(badDir, "real-src");
    const realContent = path.join(realSrc, "content");
    const realTech = path.join(realContent, "tech");
    await mkdir(realTech, { recursive: true });
    const baseManifestRaw = await readFile(DEFAULT_MANIFEST_PATH, "utf8");
    const approvedNoteRaw = await readFile(
      new URL("../src/content/tech/evidence-gated-static-delivery.md", import.meta.url),
      "utf8"
    );
    await writeFile(path.join(realContent, "publication-manifest.json"), baseManifestRaw, "utf8");
    await writeFile(
      path.join(realTech, "evidence-gated-static-delivery.md"),
      approvedNoteRaw,
      "utf8"
    );
    const fakeWww = path.join(badDir, "www");
    const linkedSrc = path.join(fakeWww, "src");
    await mkdir(fakeWww, { recursive: true });

    if (process.platform === "win32") {
      spawnSync(
        "powershell.exe",
        [
          "-NoProfile",
          "-NonInteractive",
          "-Command",
          `New-Item -ItemType Junction -Path '${linkDir}' -Target '${targetDir}' | Out-Null; New-Item -ItemType Junction -Path '${linkedSrc}' -Target '${realSrc}' | Out-Null`,
        ],
        { stdio: "ignore" }
      );
    } else {
      await symlink(targetDir, linkDir, "dir");
      await symlink(realSrc, linkedSrc, "dir");
    }
    assert.throws(
      () => loadApprovedPublicationManifest(path.join(linkDir, "publication-manifest.json")),
      /symlink or reparse point/
    );
    assert.throws(
      () =>
        loadApprovedPublicationManifest(
          path.join(linkedSrc, "content", "publication-manifest.json")
        ),
      /symlink or reparse point/
    );
    assert.throws(
      () =>
        loadApprovedPublicationManifest(
          path.join(linkedSrc, "content", "publication-manifest.json"),
          badDir
        ),
      /symlink or reparse point/
    );
  } finally {
    await rm(badDir, { recursive: true, force: true });
  }
});
