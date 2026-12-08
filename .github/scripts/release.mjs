import fs from "node:fs";
import crypto from "node:crypto";
import path from "node:path";
import zlib from "node:zlib";
import childProcess from "node:child_process";
import { pathToFileURL } from "node:url";

const BASELINE = "0.1.0";
const SHA = /^[0-9a-f]{40}$/;
const ASSET_ZIP_PATTERN =
  /^swa-site-v((?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*))-([0-9a-f]{40})\.zip$/;
const MAX_RELEASE_ASSET_BYTES = 100 * 1024 * 1024;
const MAX_RELEASE_FILES = 20_000;
const REQUIRED_RELEASE_FILES = [
  "index.html",
  "404.html",
  "robots.txt",
  "staticwebapp.config.json",
  "release.json",
];
const SELECTION_FIELDS = new Set([
  "version",
  "releaseSha",
  "source",
  "artifactId",
  "assetName",
  "checksumAssetName",
  "expectedDigest",
  "fingerprint",
]);

export function parseVersion(value) {
  const match = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.exec(value);
  if (!match) throw new Error(`Invalid release version: ${value}`);
  const parts = match.slice(1).map(Number);
  if (parts.some((part) => !Number.isSafeInteger(part)))
    throw new Error(`Release version exceeds safe integer range: ${value}`);
  return parts;
}

function compare(a, b) {
  const aa = parseVersion(a);
  const bb = parseVersion(b);
  for (let i = 0; i < 3; i++) if (aa[i] !== bb[i]) return aa[i] - bb[i];
  return 0;
}

export function selectRelease(
  tags,
  releases,
  classification,
  revision,
  rollbackInput = "",
) {
  if (!["material", "fix", "rollback"].includes(classification))
    throw new Error("Invalid change classification");
  if (!SHA.test(revision)) throw new Error("Invalid revision");
  const options =
    rollbackInput !== null && typeof rollbackInput === "object"
      ? rollbackInput
      : { rollbackTag: rollbackInput };
  const {
    rollbackTag = "",
    rollbackSha = "",
    rollbackRunId = "",
    rollbackRun = null,
    runArtifacts = [],
  } = options;
  if (
    classification !== "rollback" &&
    (rollbackTag !== "" || rollbackSha !== "" || rollbackRunId !== "")
  )
    throw new Error(
      "Rollback selector inputs may only be specified when change_type is rollback",
    );
  const versionTags = tags.filter((tag) => tag.name.startsWith("v"));
  const seen = new Set();
  const tagByName = new Map();
  for (const tag of versionTags) {
    const version = tag.name.slice(1);
    parseVersion(version);
    if (
      compare(version, BASELINE) < 0 ||
      seen.has(tag.name) ||
      !SHA.test(tag.commit?.sha)
    )
      throw new Error(`Invalid or duplicate release tag: ${tag.name}`);
    seen.add(tag.name);
    tagByName.set(tag.name, tag);
  }
  const published = new Set();
  const publishedByTag = new Map();
  for (const release of releases) {
    if (!release.tag_name.startsWith("v")) continue;
    parseVersion(release.tag_name.slice(1));
    if (
      release.draft ||
      release.prerelease ||
      !seen.has(release.tag_name) ||
      published.has(release.tag_name)
    )
      throw new Error(`Invalid release history: ${release.tag_name}`);
    published.add(release.tag_name);
    publishedByTag.set(release.tag_name, release);
  }
  if (published.size !== seen.size)
    throw new Error("Release tag without a published release");
  const history = {
    tags: versionTags.map(({ name, commit }) => [name, commit.sha]).sort(),
    releases: releases
      .filter((release) => published.has(release.tag_name))
      .map((release) => [release.tag_name, release.id ?? null])
      .sort((a, b) => a[0].localeCompare(b[0])),
  };
  if (classification === "rollback") {
    if (typeof rollbackTag !== "string" || !rollbackTag.startsWith("v"))
      throw new Error(
        "Rollback requires a published release tag (for example v0.1.0)",
      );
    const targetVersion = rollbackTag.slice(1);
    parseVersion(targetVersion);
    const targetRelease = publishedByTag.get(rollbackTag);
    const targetTag = tagByName.get(rollbackTag);
    if (!targetRelease)
      throw new Error(
        `Published release not found for rollback tag: ${rollbackTag}`,
      );
    if (rollbackSha !== "" && !SHA.test(rollbackSha))
      throw new Error("Invalid rollback_sha");
    if (rollbackRunId !== "" && !/^[1-9]\d*$/.test(rollbackRunId))
      throw new Error("Invalid rollback_run_id");
    if (rollbackRunId !== "") {
      if (
        !rollbackRun ||
        typeof rollbackRun !== "object" ||
        rollbackRun.id !== Number(rollbackRunId) ||
        rollbackRun.event !== "workflow_dispatch" ||
        rollbackRun.head_branch !== "main" ||
        rollbackRun.conclusion !== "success" ||
        !SHA.test(rollbackRun.head_sha ?? "")
      )
        throw new Error(
          "Rollback workflow run must be a successful main workflow_dispatch run",
        );
      if (rollbackSha !== "" && rollbackRun.head_sha !== rollbackSha)
        throw new Error(
          "Rollback workflow run head_sha does not match rollback_sha",
        );
      const targetSha = rollbackRun.head_sha;
      const site = (Array.isArray(runArtifacts) ? runArtifacts : []).filter(
        (artifact) =>
          artifact.name === `swa-site-${targetSha}` && !artifact.expired,
      );
      if (
        site.length !== 1 ||
        !Number.isSafeInteger(site[0].id) ||
        site[0].id <= 0 ||
        !/^sha256:[0-9a-f]{64}$/.test(site[0].digest ?? "") ||
        !(
          site[0].size_in_bytes > 0 &&
          site[0].size_in_bytes <= MAX_RELEASE_ASSET_BYTES
        ) ||
        site[0].workflow_run?.id !== rollbackRun.id ||
        site[0].workflow_run?.head_sha !== targetSha
      )
        throw new Error(
          `Workflow run ${rollbackRunId} has no valid retained swa-site artifact`,
        );
      const fingerprint = crypto
        .createHash("sha256")
        .update(
          JSON.stringify({
            ...history,
            rollback: [
              "actions-artifact",
              rollbackTag,
              rollbackRunId,
              site[0].id,
              site[0].digest,
            ],
          }),
        )
        .digest("hex");
      return {
        version: targetVersion,
        releaseSha: targetSha,
        source: "actions-artifact",
        artifactId: String(site[0].id),
        assetName: `swa-site-${targetSha}.zip`,
        expectedDigest: site[0].digest.slice("sha256:".length),
        fingerprint,
      };
    }
    const assets = Array.isArray(targetRelease.assets)
      ? targetRelease.assets
      : [];
    const assetNames = new Set(
      assets
        .filter((asset) => !asset.state || asset.state === "uploaded")
        .map((asset) => asset.name),
    );
    const candidates = [];
    for (const asset of assets) {
      const match = ASSET_ZIP_PATTERN.exec(asset.name ?? "");
      if (
        match !== null &&
        match[1] === targetVersion &&
        (!asset.state || asset.state === "uploaded") &&
        assetNames.has(`${asset.name}.sha256`)
      ) {
        candidates.push({ asset, sha: match[2] });
      }
    }
    const desiredSha = rollbackSha || targetTag.commit.sha;
    const matching = candidates.filter((c) => c.sha === desiredSha);
    if (matching.length === 0) {
      if (rollbackSha)
        throw new Error(
          `Published release ${rollbackTag} is missing verified immutable artifact assets for ${rollbackSha}`,
        );
      if (candidates.length > 0)
        throw new Error(
          `Specify rollback_sha to select an exact artifact revision from ${rollbackTag}`,
        );
      throw new Error(
        `Published release ${rollbackTag} is missing verified immutable artifact assets; provide rollback_run_id for a retained Actions build artifact`,
      );
    }
    if (matching.length > 1)
      throw new Error(
        `Ambiguous immutable artifact assets on ${rollbackTag} for ${desiredSha}`,
      );
    const selectedZip = matching[0].asset;
    const fingerprint = crypto
      .createHash("sha256")
      .update(
        JSON.stringify({
          ...history,
          rollback: [
            "release-asset",
            rollbackTag,
            selectedZip.name,
            selectedZip.id ?? null,
            selectedZip.digest ?? null,
          ],
        }),
      )
      .digest("hex");
    return {
      version: targetVersion,
      releaseSha: desiredSha,
      source: "release-asset",
      assetName: selectedZip.name,
      checksumAssetName: `${selectedZip.name}.sha256`,
      fingerprint,
    };
  }
  const fingerprint = crypto
    .createHash("sha256")
    .update(JSON.stringify(history))
    .digest("hex");
  if (!versionTags.length) {
    if (classification === "fix")
      throw new Error(
        "No release exists; select material to establish the baseline",
      );
    return { version: BASELINE, releaseSha: "", fingerprint };
  }
  versionTags.sort((a, b) => compare(b.name.slice(1), a.name.slice(1)));
  const releaseSha = versionTags[0].commit.sha;
  if (classification === "fix")
    return { version: versionTags[0].name.slice(1), releaseSha, fingerprint };
  if (releaseSha === revision)
    throw new Error("Current revision is already the latest release");
  const parts = parseVersion(versionTags[0].name.slice(1));
  parts[2]++;
  if (!Number.isSafeInteger(parts[2])) throw new Error("Version overflow");
  return { version: parts.join("."), releaseSha, fingerprint };
}

export function metadata(version, revision, run, attempt) {
  parseVersion(version);
  if (
    !SHA.test(revision) ||
    !/^[1-9]\d*$/.test(run) ||
    !/^[1-9]\d*$/.test(attempt)
  )
    throw new Error("Invalid release metadata");
  return { version, revision, run, attempt };
}

export function verifyMetadata(actual, expected) {
  if (
    !actual ||
    typeof actual !== "object" ||
    Object.keys(expected).some((key) => actual[key] !== expected[key])
  )
    throw new Error("Live release metadata does not match this deployment");
}

function collectReleaseFiles(rootDir, currentDir = rootDir, prefix = "") {
  const entries = fs.readdirSync(currentDir, { withFileTypes: true });
  const collected = [];
  for (const entry of entries) {
    const fullPath = path.join(currentDir, entry.name);
    const stat = fs.lstatSync(fullPath);
    const relativePath = prefix ? `${prefix}/${entry.name}` : entry.name;
    if (stat.isSymbolicLink())
      throw new Error(
        `Symlinks are not permitted in release artifacts: ${relativePath}`,
      );
    if (stat.isDirectory()) {
      collected.push(...collectReleaseFiles(rootDir, fullPath, relativePath));
    } else if (stat.isFile()) {
      collected.push({ relativePath, fullPath });
    } else {
      throw new Error(
        `Non-regular entries are not permitted in release artifacts: ${relativePath}`,
      );
    }
  }
  return collected;
}

function buildDeterministicZip(files) {
  const localParts = [];
  const centralParts = [];
  let localOffset = 0;
  let totalExpandedBytes = 0;
  for (const file of files) {
    const nameBytes = Buffer.from(file.relativePath, "utf8");
    const rawBytes = fs.readFileSync(file.fullPath);
    totalExpandedBytes += rawBytes.length;
    if (totalExpandedBytes > MAX_RELEASE_ASSET_BYTES)
      throw new Error("Expanded release artifact exceeds the size limit");
    const compressedBytes = zlib.deflateRawSync(rawBytes, { level: 9 });
    const crc = zlib.crc32(rawBytes) >>> 0;

    const localHeader = Buffer.alloc(30);
    localHeader.writeUInt32LE(0x04034b50, 0);
    localHeader.writeUInt16LE(20, 4);
    localHeader.writeUInt16LE(0x0800, 6);
    localHeader.writeUInt16LE(8, 8);
    localHeader.writeUInt16LE(0x0000, 10);
    localHeader.writeUInt16LE(0x0021, 12);
    localHeader.writeUInt32LE(crc, 14);
    localHeader.writeUInt32LE(compressedBytes.length, 18);
    localHeader.writeUInt32LE(rawBytes.length, 22);
    localHeader.writeUInt16LE(nameBytes.length, 26);
    localHeader.writeUInt16LE(0, 28);
    localParts.push(localHeader, nameBytes, compressedBytes);

    const centralHeader = Buffer.alloc(46);
    centralHeader.writeUInt32LE(0x02014b50, 0);
    centralHeader.writeUInt16LE(0x0314, 4);
    centralHeader.writeUInt16LE(20, 6);
    centralHeader.writeUInt16LE(0x0800, 8);
    centralHeader.writeUInt16LE(8, 10);
    centralHeader.writeUInt16LE(0x0000, 12);
    centralHeader.writeUInt16LE(0x0021, 14);
    centralHeader.writeUInt32LE(crc, 16);
    centralHeader.writeUInt32LE(compressedBytes.length, 20);
    centralHeader.writeUInt32LE(rawBytes.length, 24);
    centralHeader.writeUInt16LE(nameBytes.length, 28);
    centralHeader.writeUInt16LE(0, 30);
    centralHeader.writeUInt16LE(0, 32);
    centralHeader.writeUInt16LE(0, 34);
    centralHeader.writeUInt16LE(0, 36);
    centralHeader.writeUInt32LE((0o100644 << 16) >>> 0, 38);
    centralHeader.writeUInt32LE(localOffset, 42);
    centralParts.push(centralHeader, nameBytes);

    localOffset +=
      localHeader.length + nameBytes.length + compressedBytes.length;
  }

  const centralSize = centralParts.reduce((sum, part) => sum + part.length, 0);
  const endRecord = Buffer.alloc(22);
  endRecord.writeUInt32LE(0x06054b50, 0);
  endRecord.writeUInt16LE(0, 4);
  endRecord.writeUInt16LE(0, 6);
  endRecord.writeUInt16LE(files.length, 8);
  endRecord.writeUInt16LE(files.length, 10);
  endRecord.writeUInt32LE(centralSize, 12);
  endRecord.writeUInt32LE(localOffset, 16);
  endRecord.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, ...centralParts, endRecord]);
}

export function packageReleaseAsset(sourceDir, outputDir, version, revision) {
  parseVersion(version);
  if (!SHA.test(revision))
    throw new Error("Invalid release revision for packaging");
  const files = collectReleaseFiles(sourceDir).sort((a, b) =>
    a.relativePath < b.relativePath
      ? -1
      : a.relativePath > b.relativePath
        ? 1
        : 0,
  );
  if (files.length === 0 || files.length > MAX_RELEASE_FILES)
    throw new Error("Release artifact has an invalid file count");
  const names = new Set(files.map((file) => file.relativePath));
  for (const requiredFile of REQUIRED_RELEASE_FILES) {
    if (!names.has(requiredFile))
      throw new Error(
        `Release artifact is missing required static file: ${requiredFile}`,
      );
  }
  const zipBytes = buildDeterministicZip(files);
  if (zipBytes.length > MAX_RELEASE_ASSET_BYTES)
    throw new Error("Compressed release artifact exceeds the size limit");
  const assetName = `swa-site-v${version}-${revision}.zip`;
  const checksumAssetName = `${assetName}.sha256`;
  const digest = crypto.createHash("sha256").update(zipBytes).digest("hex");
  fs.mkdirSync(outputDir, { recursive: true });
  const assetPath = path.join(outputDir, assetName);
  const checksumPath = path.join(outputDir, checksumAssetName);
  fs.writeFileSync(assetPath, zipBytes);
  fs.writeFileSync(checksumPath, `${digest}  ${assetName}\n`);
  return { assetName, checksumAssetName, assetPath, checksumPath, digest };
}

export function verifyRollbackAsset(
  assetPath,
  checksumPath,
  version,
  targetSha,
) {
  parseVersion(version);
  if (!SHA.test(targetSha)) throw new Error("Invalid rollback target revision");
  const expectedAssetName = `swa-site-v${version}-${targetSha}.zip`;
  const expectedChecksumName = `${expectedAssetName}.sha256`;
  if (
    path.basename(assetPath) !== expectedAssetName ||
    path.basename(checksumPath) !== expectedChecksumName
  )
    throw new Error("Unexpected rollback release asset filename");
  if (!fs.existsSync(assetPath) || !fs.existsSync(checksumPath))
    throw new Error("Rollback release asset or SHA-256 sidecar is missing");
  const assetBytes = fs.readFileSync(assetPath);
  if (assetBytes.length === 0 || assetBytes.length > MAX_RELEASE_ASSET_BYTES)
    throw new Error("Rollback release asset has an invalid size");
  const checksumLine = fs.readFileSync(checksumPath, "utf8");
  const match = /^([0-9a-f]{64})  ([^\r\n]+)\r?\n?$/.exec(checksumLine);
  if (!match || match[2] !== expectedAssetName)
    throw new Error("Malformed rollback SHA-256 sidecar");
  const actualDigest = crypto
    .createHash("sha256")
    .update(assetBytes)
    .digest("hex");
  if (actualDigest !== match[1])
    throw new Error("Rollback release asset SHA-256 digest mismatch");
  return { assetName: expectedAssetName, digest: actualDigest };
}

export function verifyArtifactDigest(archivePath, expectedDigest) {
  if (!/^[0-9a-f]{64}$/.test(expectedDigest ?? ""))
    throw new Error("Invalid expected artifact SHA-256 digest");
  if (!fs.existsSync(archivePath))
    throw new Error("Rollback artifact archive is missing");
  const bytes = fs.readFileSync(archivePath);
  if (bytes.length === 0 || bytes.length > MAX_RELEASE_ASSET_BYTES)
    throw new Error("Rollback artifact archive has an invalid size");
  const actualDigest = crypto.createHash("sha256").update(bytes).digest("hex");
  if (actualDigest !== expectedDigest)
    throw new Error("Rollback artifact SHA-256 digest mismatch");
  return { digest: actualDigest };
}

export function verifyRollbackMetadata(
  metadataPath,
  expectedVersion,
  expectedRevision,
) {
  parseVersion(expectedVersion);
  if (!SHA.test(expectedRevision))
    throw new Error("Invalid expected rollback revision");
  const parsed = JSON.parse(fs.readFileSync(metadataPath, "utf8"));
  if (!parsed || typeof parsed !== "object" || Object.keys(parsed).length !== 4)
    throw new Error("Restored release.json has an unexpected schema");
  const validated = metadata(
    parsed.version,
    parsed.revision,
    parsed.run,
    parsed.attempt,
  );
  if (
    validated.version !== expectedVersion ||
    validated.revision !== expectedRevision
  )
    throw new Error(
      "Restored release.json does not match the selected rollback release",
    );
  return validated;
}

export function extractSelectionField(selectionJson, field) {
  if (!SELECTION_FIELDS.has(field))
    throw new Error(`Unsupported release selection field: ${field}`);
  const parsed = JSON.parse(selectionJson);
  const value = parsed?.[field];
  if (typeof value !== "string" || value.length === 0)
    throw new Error(`Missing release selection field: ${field}`);
  return value;
}

const MAX_GH_API_BUFFER_BYTES = 64 * 1024 * 1024;

export function ghApiJson(args, run = childProcess.execFileSync) {
  return JSON.parse(
    run("gh", args, {
      encoding: "utf8",
      maxBuffer: MAX_GH_API_BUFFER_BYTES,
      stdio: ["ignore", "pipe", "inherit"],
    }),
  );
}

export function selectReleaseFromGitHub(
  env = process.env,
  queryJson = ghApiJson,
) {
  const {
    GITHUB_REPOSITORY: repo,
    CHANGE_TYPE: classification,
    DEPLOYMENT_SHA: revision,
    ROLLBACK_TAG: rollbackTag = "",
    ROLLBACK_SHA: rollbackSha = "",
    ROLLBACK_RUN_ID: rollbackRunId = "",
  } = env;
  if (!repo || !/^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/.test(repo))
    throw new Error("Invalid GITHUB_REPOSITORY");
  if (rollbackRunId !== "" && !/^[1-9]\d*$/.test(rollbackRunId))
    throw new Error("Invalid rollback_run_id");
  const tags = queryJson([
    "api",
    "--paginate",
    "--slurp",
    `repos/${repo}/tags?per_page=100`,
  ]).flat();
  const releases = queryJson([
    "api",
    "--paginate",
    "--slurp",
    `repos/${repo}/releases?per_page=100`,
  ]).flat();
  let rollbackRun = null;
  let runArtifacts = [];
  if (rollbackRunId !== "") {
    rollbackRun = queryJson([
      "api",
      `repos/${repo}/actions/runs/${rollbackRunId}`,
    ]);
    runArtifacts = queryJson([
      "api",
      "--paginate",
      "--slurp",
      `repos/${repo}/actions/runs/${rollbackRunId}/artifacts?per_page=100`,
    ]).flatMap((page) => (Array.isArray(page) ? page : (page.artifacts ?? [])));
  }
  return selectRelease(tags, releases, classification, revision, {
    rollbackTag,
    rollbackSha,
    rollbackRunId,
    rollbackRun,
    runArtifacts,
  });
}

export function runReleaseCli(
  argv,
  append = fs.appendFileSync,
  log = console.log,
  env = process.env,
  queryJson = ghApiJson,
) {
  const [command, ...args] = argv;
  if (command === "select-live") {
    const [outputFile] = args;
    const selected = selectReleaseFromGitHub(env, queryJson);
    const serialized = JSON.stringify(selected);
    if (outputFile) {
      append(
        outputFile,
        `version=${selected.version}\nselection=${serialized}\n`,
      );
    }
    log(serialized);
  } else if (command === "select") {
    const [
      tagsFile,
      releasesFile,
      classification,
      revision,
      outputFile,
      rollbackTag = "",
      rollbackSha = "",
      rollbackRunId = "",
      rollbackRunFile = "",
      rollbackArtifactsFile = "",
    ] = args;
    const readPages = (file) =>
      JSON.parse(fs.readFileSync(file, "utf8")).flat();
    const rollbackRun = rollbackRunFile
      ? JSON.parse(fs.readFileSync(rollbackRunFile, "utf8"))
      : null;
    const runArtifacts = rollbackArtifactsFile
      ? JSON.parse(fs.readFileSync(rollbackArtifactsFile, "utf8")).flatMap(
          (page) => (Array.isArray(page) ? page : (page.artifacts ?? [])),
        )
      : [];
    const selected = selectRelease(
      readPages(tagsFile),
      readPages(releasesFile),
      classification,
      revision,
      {
        rollbackTag,
        rollbackSha,
        rollbackRunId,
        rollbackRun,
        runArtifacts,
      },
    );
    const serialized = JSON.stringify(selected);
    if (outputFile) {
      append(
        outputFile,
        `version=${selected.version}\nselection=${serialized}\n`,
      );
    }
    log(serialized);
  } else if (command === "selection-field") {
    const [selectionJson, field] = args;
    log(extractSelectionField(selectionJson, field));
  } else if (command === "package") {
    const [sourceDir, outputDir, version, revision, outputFile] = args;
    const packaged = packageReleaseAsset(
      sourceDir,
      outputDir,
      version,
      revision,
    );
    if (outputFile) {
      append(
        outputFile,
        `asset_name=${packaged.assetName}\nasset_digest=${packaged.digest}\n`,
      );
    }
    log(JSON.stringify(packaged));
  } else if (command === "verify-rollback-asset") {
    const [assetPath, checksumPath, version, targetSha] = args;
    log(
      JSON.stringify(
        verifyRollbackAsset(assetPath, checksumPath, version, targetSha),
      ),
    );
  } else if (command === "verify-artifact-digest") {
    const [archivePath, expectedDigest] = args;
    log(JSON.stringify(verifyArtifactDigest(archivePath, expectedDigest)));
  } else if (command === "verify-rollback-metadata") {
    const [metadataFile, version, targetSha, outputFile] = args;
    const verified = verifyRollbackMetadata(metadataFile, version, targetSha);
    if (outputFile) {
      append(
        outputFile,
        `deployed_sha=${verified.revision}\ndeployed_run=${verified.run}\nattempt=${verified.attempt}\n`,
      );
    }
    log(JSON.stringify(verified));
  } else if (command === "write" || command === "verify") {
    const [file, version, revision, run, attempt] = args;
    const expected = metadata(version, revision, run, attempt);
    if (command === "write")
      fs.writeFileSync(file, JSON.stringify(expected) + "\n");
    else verifyMetadata(JSON.parse(fs.readFileSync(file, "utf8")), expected);
  } else {
    throw new Error("Unknown release command");
  }
}

if (import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  runReleaseCli(process.argv.slice(2));
}
