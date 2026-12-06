import { createHash } from "node:crypto";
import {
  closeSync,
  constants as fsConstants,
  existsSync,
  fstatSync,
  lstatSync,
  openSync,
  readFileSync,
  realpathSync,
} from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export function resolveDefaultManifestPath(
  moduleDir: string = path.dirname(fileURLToPath(import.meta.url)),
  cwd: string = process.cwd()
): string {
  const candidates = [
    path.resolve(moduleDir, "../content/publication-manifest.json"),
    path.resolve(cwd, "src/content/publication-manifest.json"),
    path.resolve(cwd, "www/src/content/publication-manifest.json"),
  ];
  for (const candidate of candidates) {
    if (existsSync(candidate)) {
      return candidate;
    }
  }
  return candidates[0]!;
}

export const DEFAULT_MANIFEST_PATH = resolveDefaultManifestPath();
export const MAX_ENTRY_BYTES = 256 * 1024;

const SAFE_SLUG = /^[a-z0-9-]+$/;
const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;
const SHA256_HEX = /^[0-9a-f]{64}$/;
const CANONICAL_ORIGIN = "https://jamula.net/";

export interface ApprovalRecord {
  status: "approved" | "pending" | "revoked";
  approver: string;
  approvedDate: string;
  provenance?: string;
  scope?: string;
}

export interface BaselineDiscipline {
  name: string;
  highlights: string[];
}

export interface BaselineCorePage {
  id: string;
  title: string;
  canonicalUrl: string;
  summary: string;
}

export interface BaselineMetadata {
  id: string;
  name: string;
  operatorName: string;
  founder: string;
  title: string;
  pageTitle: string;
  metaDescription: string;
  canonicalUrl: string;
  llmsIndexUrl: string;
  llmsFullUrl: string;
  inquiryEmail: string;
  publishedDate: string;
  summary: string;
  overviewSummary: string;
  body: string;
  offeringLead: string;
  responsibleAiSummary: string;
  disciplines: BaselineDiscipline[];
  corePages: BaselineCorePage[];
}

export interface VerifiedTechEntry {
  id: string;
  sourcePath: string;
  canonicalUrl: string;
  publishedDate: string;
  sha256: string;
  title: string;
  description: string;
  summary: string;
  body: string;
  approval: ApprovalRecord;
}

export interface VerifiedPublicationManifest {
  schemaVersion: 1;
  manifestVersion: string;
  ownerApproval: ApprovalRecord;
  baseline: BaselineMetadata;
  publishedEntries: VerifiedTechEntry[];
  excludedEntryIds: string[];
  allowedUrls: Set<string>;
}

function asObject(value: unknown, label: string): Record<string, unknown> {
  if (typeof value !== "object" || value === null || Array.isArray(value)) {
    throw new Error(`${label} must be a JSON object.`);
  }
  return value as Record<string, unknown>;
}

function requireNonEmptyString(value: unknown, label: string): string {
  if (typeof value !== "string" || value.trim().length === 0) {
    throw new Error(`${label} must be a non-empty string.`);
  }
  return value.trim();
}

function requireIsoDate(value: unknown, label: string): string {
  const text = requireNonEmptyString(value, label);
  if (!ISO_DATE.test(text)) {
    throw new Error(`${label} must be formatted as YYYY-MM-DD.`);
  }
  return text;
}

function requireCanonicalUrl(value: unknown, label: string): string {
  const url = requireNonEmptyString(value, label);
  if (!url.startsWith(CANONICAL_ORIGIN)) {
    throw new Error(`${label} must use canonical origin ${CANONICAL_ORIGIN}.`);
  }
  return url;
}

function sameSegmentName(left: string, right: string): boolean {
  return process.platform === "win32" ? left.toLowerCase() === right.toLowerCase() : left === right;
}

export function resolveTrustedPublicationRoot(
  resolvedManifest: string,
  explicitRoot?: string
): string {
  if (explicitRoot !== undefined) {
    return path.resolve(explicitRoot);
  }
  const contentDir = path.dirname(resolvedManifest);
  const srcDir = path.dirname(contentDir);
  const wwwDir = path.dirname(srcDir);
  if (
    sameSegmentName(path.basename(contentDir), "content") &&
    sameSegmentName(path.basename(srcDir), "src") &&
    sameSegmentName(path.basename(wwwDir), "www")
  ) {
    return path.dirname(wwwDir);
  }
  return contentDir;
}

export function assertNotSymlinkOrReparse(targetPath: string, label: string): void {
  const stats = lstatSync(targetPath);
  const realTarget = realpathSync(targetPath);
  const expectedTarget = path.join(
    realpathSync(path.dirname(targetPath)),
    path.basename(targetPath)
  );
  if (stats.isSymbolicLink() || path.relative(expectedTarget, realTarget) !== "") {
    throw new Error(`${label} must not be a symlink or reparse point.`);
  }
}

export function assertPathWithinRootNoSymlinks(
  targetPath: string,
  trustedRoot: string,
  label: string
): void {
  const resolvedRoot = path.resolve(trustedRoot);
  const resolvedTarget = path.resolve(targetPath);
  const relative = path.relative(resolvedRoot, resolvedTarget);
  if (relative.startsWith("..") || path.isAbsolute(relative)) {
    throw new Error(`${label} escapes trusted publication root.`);
  }
  assertNotSymlinkOrReparse(resolvedRoot, label);
  const segments = relative.length === 0 ? [] : relative.split(path.sep);
  let current = resolvedRoot;
  for (const segment of segments) {
    current = path.join(current, segment);
    assertNotSymlinkOrReparse(current, label);
  }
}

function readVerifiedFileText(filePath: string, trustedRoot: string, label: string): string {
  const openFlags = fsConstants.O_RDONLY | (fsConstants.O_NOFOLLOW ?? 0);
  let fd: number;
  try {
    fd = openSync(filePath, openFlags);
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ELOOP") {
      throw new Error(`${label} must not be a symlink or reparse point.`);
    }
    throw error;
  }

  try {
    const fdStats = fstatSync(fd);
    assertPathWithinRootNoSymlinks(filePath, trustedRoot, label);
    const leafStats = lstatSync(filePath);
    if (leafStats.dev !== fdStats.dev || leafStats.ino !== fdStats.ino) {
      throw new Error(`${label} changed during verification.`);
    }
    if (!fdStats.isFile() || fdStats.size <= 0 || fdStats.size > MAX_ENTRY_BYTES) {
      throw new Error(`${label} has an invalid byte length or file type.`);
    }
    return readFileSync(fd, "utf8");
  } finally {
    closeSync(fd);
  }
}

export function computeNormalizedSha256(rawContent: string): string {
  const normalized = rawContent.replace(/\r\n/g, "\n");
  return createHash("sha256").update(normalized, "utf8").digest("hex");
}

function unquoteYamlScalar(rawValue: string, slug: string): string {
  if (rawValue.startsWith("'")) {
    let result = "";
    for (let i = 1; i < rawValue.length; i++) {
      if (rawValue[i] === "'") {
        if (rawValue[i + 1] === "'") {
          result += "'";
          i++;
          continue;
        }
        const trailing = rawValue.slice(i + 1).trim();
        if (trailing.length === 0 || trailing.startsWith("#")) {
          return result;
        }
        throw new Error(`Published entry '${slug}' contains malformed frontmatter.`);
      }
      result += rawValue[i];
    }
    throw new Error(`Published entry '${slug}' contains malformed frontmatter.`);
  }

  if (rawValue.startsWith('"')) {
    let result = "";
    for (let i = 1; i < rawValue.length; i++) {
      if (rawValue[i] === "\\" && i + 1 < rawValue.length) {
        result += rawValue[i + 1];
        i++;
        continue;
      }
      if (rawValue[i] === '"') {
        const trailing = rawValue.slice(i + 1).trim();
        if (trailing.length === 0 || trailing.startsWith("#")) {
          return result;
        }
        throw new Error(`Published entry '${slug}' contains malformed frontmatter.`);
      }
      result += rawValue[i];
    }
    throw new Error(`Published entry '${slug}' contains malformed frontmatter.`);
  }

  return rawValue.replace(/(?:^|\s)#.*$/, "").trim();
}

function parseMarkdownEntry(
  slug: string,
  raw: string
): {
  title: string;
  description: string;
  publishedDate: string;
  summary: string;
  draft: boolean;
  body: string;
} {
  const normalized = raw.replace(/\r\n/g, "\n");
  if (!normalized.startsWith("---\n")) {
    throw new Error(`Published entry '${slug}' is missing YAML frontmatter.`);
  }
  const closingIndex = normalized.indexOf("\n---\n", 4);
  if (closingIndex < 0) {
    throw new Error(`Published entry '${slug}' has unterminated YAML frontmatter.`);
  }
  const frontmatter = normalized.slice(4, closingIndex);
  const body = normalized.slice(closingIndex + 5).trim();
  const fields: Record<string, string> = {};
  let activeKey: string | undefined;
  let activeJoin = " ";
  const blockLines: string[] = [];

  const flush = (): void => {
    if (activeKey !== undefined) {
      fields[activeKey] = blockLines.join(activeJoin).trim();
      activeKey = undefined;
      blockLines.length = 0;
    }
  };

  for (const rawLine of frontmatter.split("\n")) {
    if (rawLine.trim().length === 0 || rawLine.trimStart().startsWith("#")) {
      continue;
    }
    if (activeKey !== undefined && (rawLine.startsWith("  ") || rawLine.startsWith("\t"))) {
      blockLines.push(rawLine.trim());
      continue;
    }
    flush();
    const colon = rawLine.indexOf(":");
    if (colon <= 0) {
      throw new Error(`Published entry '${slug}' contains malformed frontmatter.`);
    }
    const key = rawLine.slice(0, colon).trim();
    const rawValue = rawLine.slice(colon + 1).trim();
    if (rawValue === ">" || rawValue === ">-" || rawValue === "|" || rawValue === "|-") {
      activeKey = key;
      activeJoin = rawValue.startsWith("|") ? "\n" : " ";
      continue;
    }
    fields[key] = unquoteYamlScalar(rawValue, slug);
  }
  flush();

  const title = requireNonEmptyString(fields["title"], `Entry '${slug}' frontmatter title`);
  const description = requireNonEmptyString(
    fields["description"],
    `Entry '${slug}' frontmatter description`
  );
  const publishedDate = requireIsoDate(
    fields["publishedDate"],
    `Entry '${slug}' frontmatter publishedDate`
  );
  const summary = requireNonEmptyString(fields["summary"], `Entry '${slug}' frontmatter summary`);
  let draft = false;
  if (Object.hasOwn(fields, "draft")) {
    const draftFlag = fields["draft"]!.toLowerCase();
    if (draftFlag === "true") {
      draft = true;
    } else if (draftFlag !== "false") {
      throw new Error(`Published entry '${slug}' has unsupported draft frontmatter value.`);
    }
  }
  if (body.length === 0) {
    throw new Error(`Published entry '${slug}' has an empty Markdown body.`);
  }

  return { title, description, publishedDate, summary, draft, body };
}

function parseBaseline(rawBaseline: unknown): BaselineMetadata {
  const baseline = asObject(rawBaseline, "manifest.baseline");
  const disciplinesRaw = baseline["disciplines"];
  if (!Array.isArray(disciplinesRaw) || disciplinesRaw.length === 0) {
    throw new Error("manifest.baseline.disciplines must be a non-empty array.");
  }
  const disciplines = disciplinesRaw.map((item, idx) => {
    const record = asObject(item, `manifest.baseline.disciplines[${idx}]`);
    const highlightsRaw = record["highlights"];
    if (!Array.isArray(highlightsRaw) || highlightsRaw.length === 0) {
      throw new Error(
        `manifest.baseline.disciplines[${idx}].highlights must be a non-empty array.`
      );
    }
    return {
      name: requireNonEmptyString(record["name"], `manifest.baseline.disciplines[${idx}].name`),
      highlights: highlightsRaw.map((h, hIdx) =>
        requireNonEmptyString(h, `manifest.baseline.disciplines[${idx}].highlights[${hIdx}]`)
      ),
    };
  });

  const corePagesRaw = baseline["corePages"];
  if (!Array.isArray(corePagesRaw) || corePagesRaw.length === 0) {
    throw new Error("manifest.baseline.corePages must be a non-empty array.");
  }
  const corePages = corePagesRaw.map((item, idx) => {
    const record = asObject(item, `manifest.baseline.corePages[${idx}]`);
    return {
      id: requireNonEmptyString(record["id"], `manifest.baseline.corePages[${idx}].id`),
      title: requireNonEmptyString(record["title"], `manifest.baseline.corePages[${idx}].title`),
      canonicalUrl: requireCanonicalUrl(
        record["canonicalUrl"],
        `manifest.baseline.corePages[${idx}].canonicalUrl`
      ),
      summary: requireNonEmptyString(
        record["summary"],
        `manifest.baseline.corePages[${idx}].summary`
      ),
    };
  });

  const canonicalUrl = requireCanonicalUrl(
    baseline["canonicalUrl"],
    "manifest.baseline.canonicalUrl"
  );
  if (canonicalUrl !== CANONICAL_ORIGIN) {
    throw new Error(`manifest.baseline.canonicalUrl must equal ${CANONICAL_ORIGIN}.`);
  }

  return {
    id: requireNonEmptyString(baseline["id"], "manifest.baseline.id"),
    name: requireNonEmptyString(baseline["name"], "manifest.baseline.name"),
    operatorName: requireNonEmptyString(baseline["operatorName"], "manifest.baseline.operatorName"),
    founder: requireNonEmptyString(baseline["founder"], "manifest.baseline.founder"),
    title: requireNonEmptyString(baseline["title"], "manifest.baseline.title"),
    pageTitle: requireNonEmptyString(baseline["pageTitle"], "manifest.baseline.pageTitle"),
    metaDescription: requireNonEmptyString(
      baseline["metaDescription"],
      "manifest.baseline.metaDescription"
    ),
    canonicalUrl,
    llmsIndexUrl: requireCanonicalUrl(baseline["llmsIndexUrl"], "manifest.baseline.llmsIndexUrl"),
    llmsFullUrl: requireCanonicalUrl(baseline["llmsFullUrl"], "manifest.baseline.llmsFullUrl"),
    inquiryEmail: requireNonEmptyString(baseline["inquiryEmail"], "manifest.baseline.inquiryEmail"),
    publishedDate: requireIsoDate(baseline["publishedDate"], "manifest.baseline.publishedDate"),
    summary: requireNonEmptyString(baseline["summary"], "manifest.baseline.summary"),
    overviewSummary: requireNonEmptyString(
      baseline["overviewSummary"],
      "manifest.baseline.overviewSummary"
    ),
    body: requireNonEmptyString(baseline["body"], "manifest.baseline.body"),
    offeringLead: requireNonEmptyString(baseline["offeringLead"], "manifest.baseline.offeringLead"),
    responsibleAiSummary: requireNonEmptyString(
      baseline["responsibleAiSummary"],
      "manifest.baseline.responsibleAiSummary"
    ),
    disciplines,
    corePages,
  };
}

export function loadApprovedPublicationManifest(
  manifestPath: string = DEFAULT_MANIFEST_PATH,
  trustedRoot?: string
): VerifiedPublicationManifest {
  const resolvedManifest = path.resolve(manifestPath);
  const contentRoot = path.dirname(resolvedManifest);
  const effectiveRoot = resolveTrustedPublicationRoot(resolvedManifest, trustedRoot);
  const rawManifest = readVerifiedFileText(resolvedManifest, effectiveRoot, "Publication manifest");

  let parsedUnknown: unknown;
  try {
    parsedUnknown = JSON.parse(rawManifest);
  } catch (error) {
    throw new Error(`Publication manifest is malformed JSON: ${(error as Error).message}`);
  }

  const root = asObject(parsedUnknown, "manifest");
  if (root["schemaVersion"] !== 1) {
    throw new Error("Publication manifest schemaVersion must be 1.");
  }
  const manifestVersion = requireNonEmptyString(
    root["manifestVersion"],
    "manifest.manifestVersion"
  );

  const ownerApprovalRaw = asObject(root["ownerApproval"], "manifest.ownerApproval");
  if (ownerApprovalRaw["status"] !== "approved") {
    throw new Error("Publication manifest lacks explicit owner approval.");
  }
  const ownerApproval: ApprovalRecord = {
    status: "approved",
    approver: requireNonEmptyString(
      ownerApprovalRaw["approver"],
      "manifest.ownerApproval.approver"
    ),
    approvedDate: requireIsoDate(
      ownerApprovalRaw["approvedDate"],
      "manifest.ownerApproval.approvedDate"
    ),
    scope: requireNonEmptyString(ownerApprovalRaw["scope"], "manifest.ownerApproval.scope"),
  };

  const baseline = parseBaseline(root["baseline"]);
  const rawEntries = root["entries"];
  if (!Array.isArray(rawEntries)) {
    throw new Error("manifest.entries must be an array.");
  }

  const seenIds = new Set<string>();
  const publishedEntries: VerifiedTechEntry[] = [];
  const excludedEntryIds: string[] = [];

  for (const [index, rawEntry] of rawEntries.entries()) {
    const entry = asObject(rawEntry, `manifest.entries[${index}]`);
    const id = requireNonEmptyString(entry["id"], `manifest.entries[${index}].id`);
    if (!SAFE_SLUG.test(id) || id === "overview" || seenIds.has(id)) {
      throw new Error(`Manifest entry '${id}' has an unsafe, reserved, or duplicate id.`);
    }
    seenIds.add(id);

    if (entry["kind"] !== "tech-note") {
      throw new Error(`Manifest entry '${id}' has unsupported kind.`);
    }

    const sourcePath = requireNonEmptyString(
      entry["sourcePath"],
      `manifest.entries[${index}].sourcePath`
    );
    const expectedSourcePath = `tech/${id}.md`;
    if (sourcePath !== expectedSourcePath) {
      throw new Error(`Manifest entry '${id}' sourcePath must equal '${expectedSourcePath}'.`);
    }

    const canonicalUrl = requireCanonicalUrl(
      entry["canonicalUrl"],
      `manifest.entries[${index}].canonicalUrl`
    );
    const expectedCanonicalUrl = `https://jamula.net/tech/${id}/`;
    if (canonicalUrl !== expectedCanonicalUrl) {
      throw new Error(`Manifest entry '${id}' canonicalUrl must equal '${expectedCanonicalUrl}'.`);
    }

    const publishedDate = requireIsoDate(
      entry["publishedDate"],
      `manifest.entries[${index}].publishedDate`
    );
    const sha256 = requireNonEmptyString(entry["sha256"], `manifest.entries[${index}].sha256`);
    if (!SHA256_HEX.test(sha256)) {
      throw new Error(`Manifest entry '${id}' sha256 must be 64 lowercase hex characters.`);
    }

    const status = entry["status"];
    if (status !== "published" && status !== "draft" && status !== "withdrawn") {
      throw new Error(`Manifest entry '${id}' has unsupported publication status.`);
    }

    const approvalRaw = asObject(entry["approval"], `manifest.entries[${index}].approval`);
    const approvalStatus = approvalRaw["status"];
    if (
      approvalStatus !== "approved" &&
      approvalStatus !== "pending" &&
      approvalStatus !== "revoked"
    ) {
      throw new Error(`Manifest entry '${id}' has unsupported approval status.`);
    }

    if (status === "draft" || status === "withdrawn") {
      excludedEntryIds.push(id);
      continue;
    }

    if (approvalStatus !== "approved") {
      throw new Error(`Manifest entry '${id}' is marked published without explicit approval.`);
    }
    const approval: ApprovalRecord = {
      status: "approved",
      approver: requireNonEmptyString(
        approvalRaw["approver"],
        `manifest.entries[${index}].approval.approver`
      ),
      approvedDate: requireIsoDate(
        approvalRaw["approvedDate"],
        `manifest.entries[${index}].approval.approvedDate`
      ),
      provenance: requireNonEmptyString(
        approvalRaw["provenance"],
        `manifest.entries[${index}].approval.provenance`
      ),
    };

    const entryFilePath = path.resolve(contentRoot, sourcePath);
    const rawMarkdown = readVerifiedFileText(
      entryFilePath,
      effectiveRoot,
      `Published entry '${id}'`
    );
    const actualSha256 = computeNormalizedSha256(rawMarkdown);
    if (actualSha256 !== sha256) {
      throw new Error(`Published entry '${id}' failed SHA-256 digest verification.`);
    }

    const parsed = parseMarkdownEntry(id, rawMarkdown);
    if (parsed.draft) {
      throw new Error(`Published entry '${id}' is flagged draft in Markdown frontmatter.`);
    }
    if (parsed.publishedDate !== publishedDate) {
      throw new Error(`Published entry '${id}' frontmatter publishedDate mismatches manifest.`);
    }

    publishedEntries.push({
      id,
      sourcePath,
      canonicalUrl,
      publishedDate,
      sha256,
      title: parsed.title,
      description: parsed.description,
      summary: parsed.summary,
      body: parsed.body,
      approval,
    });
  }

  publishedEntries.sort(
    (left, right) =>
      right.publishedDate.localeCompare(left.publishedDate) || left.id.localeCompare(right.id)
  );

  const allowedUrls = new Set<string>([
    ...baseline.corePages.map((page) => page.canonicalUrl),
    ...publishedEntries.map((entry) => entry.canonicalUrl),
  ]);

  return {
    schemaVersion: 1,
    manifestVersion,
    ownerApproval,
    baseline,
    publishedEntries,
    excludedEntryIds,
    allowedUrls,
  };
}

export function selectApprovedCollectionNotes<T extends { id: string }>(
  collectionEntries: readonly T[],
  manifest: VerifiedPublicationManifest = loadApprovedPublicationManifest()
): T[] {
  const byId = new Map(collectionEntries.map((entry) => [entry.id, entry]));
  return manifest.publishedEntries.map((approved) => {
    const matched = byId.get(approved.id);
    if (!matched) {
      throw new Error(
        `Manifest-approved tech note '${approved.id}' is missing from Astro collection.`
      );
    }
    return matched;
  });
}

export function renderLlmsTxt(manifest: VerifiedPublicationManifest): string {
  const { baseline, publishedEntries } = manifest;
  const lines = [
    `# ${baseline.name}`,
    "",
    `> ${baseline.summary}`,
    "",
    `Canonical site: ${baseline.canonicalUrl}`,
    `Direct inquiry: mailto:${baseline.inquiryEmail}`,
    "",
    "## Core Pages",
    "",
    ...baseline.corePages.map((page) => `- [${page.title}](${page.canonicalUrl}): ${page.summary}`),
    "",
    "## Technical Notes",
    "",
    ...publishedEntries.map((note) => `- [${note.title}](${note.canonicalUrl}): ${note.summary}`),
    "",
  ];
  return lines.join("\n");
}

export function renderLlmsFullTxt(manifest: VerifiedPublicationManifest): string {
  const { baseline, publishedEntries } = manifest;
  const sections = [
    `# ${baseline.name} — Full Public Reference`,
    "",
    `Source: ${baseline.canonicalUrl}`,
    `Operator: ${baseline.operatorName}`,
    `Founder: ${baseline.founder}`,
    `Direct inquiry: ${baseline.inquiryEmail}`,
    "",
    "## Offering",
    "",
    baseline.offeringLead,
    "",
    ...baseline.disciplines.flatMap((discipline, index) => [
      `### ${index + 1}. ${discipline.name}`,
      ...discipline.highlights.map((highlight) => `- ${highlight}`),
      "",
    ]),
    "## Responsible AI Approach",
    "",
    baseline.responsibleAiSummary,
    "",
    "## Technical Notes",
    "",
    ...publishedEntries.flatMap((note) => [
      `### ${note.title}`,
      `URL: ${note.canonicalUrl}`,
      `Published: ${note.publishedDate}`,
      `Summary: ${note.summary}`,
      "",
      note.body,
      "",
    ]),
  ];
  return sections.join("\n");
}
