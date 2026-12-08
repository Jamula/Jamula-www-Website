import fs from "node:fs";
import path from "node:path";
import childProcess from "node:child_process";
import { pathToFileURL } from "node:url";
import { metadata, verifyMetadata } from "./release.mjs";
import { requestPreview } from "./verify-preview.mjs";
import { assertLiveSecurityHeaders } from "./verify-swa-csp.mjs";

export const PRODUCTION_URLS = {
  net: "https://victorious-ocean-0d4abea1e.3.azurestaticapps.net",
  com: "https://icy-ocean-051fbab1e.5.azurestaticapps.net",
};

export const CUSTOM_PRODUCTION_URLS = [
  "https://jamula.net",
  "https://www.jamula.net",
  "https://jamula.com",
  "https://www.jamula.com",
];

const READINESS_ATTEMPTS = 18;
const READINESS_DELAY_MS = 10000;

export function api(endpoint, body, jq, run = childProcess.execFileSync) {
  const command = ["api", "--method", "POST", endpoint, "--input", "-"];
  if (jq) command.push("--jq", jq);
  return run("gh", command, {
    input: JSON.stringify(body),
    encoding: "utf8",
    stdio: ["pipe", "pipe", "inherit"],
  }).trim();
}

export function execute(
  action,
  args,
  env = process.env,
  request = api,
  append = fs.appendFileSync,
) {
  const {
    GITHUB_REPOSITORY: repo,
    DEPLOYMENT_SHA: sha,
    ARTIFACT_SHA: artifactSha,
    RELEASE_VERSION: version,
    GITHUB_RUN_ID: run,
    RELEASE_ATTEMPT: attempt,
    CHANGE_TYPE: classification,
    DEPLOYMENT_APP: app,
    GITHUB_SERVER_URL: server,
  } = env;
  const base = `repos/${repo}/deployments`;
  if (action === "start") {
    const deployedSha = artifactSha || sha;
    if (
      !/^[0-9a-f]{40}$/.test(sha) ||
      !/^[0-9a-f]{40}$/.test(deployedSha) ||
      !/^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(version) ||
      !/^[1-9]\d*$/.test(run) ||
      !/^[1-9]\d*$/.test(attempt) ||
      !["material", "fix", "rollback"].includes(classification) ||
      !["net", "com"].includes(app)
    )
      throw new Error("Invalid production deployment identity");
    const payload = {
      release_tag: `v${version}`,
      release_url: `${server}/${repo}/releases/tag/v${version}`,
      deployed_sha: deployedSha,
      run_id: run,
      build_attempt: attempt,
      change_type: classification,
    };
    if (deployedSha !== sha) {
      payload.workflow_sha = sha;
    }
    const id = request(
      base,
      {
        ref: deployedSha,
        auto_merge: false,
        required_contexts: [],
        environment: `production-${app}`,
        production_environment: true,
        description: `Jamula ${app} deployment for v${version}`,
        payload,
      },
      ".id",
    );
    if (!/^[1-9]\d*$/.test(id)) throw new Error("Invalid deployment ID");
    append(env.GITHUB_OUTPUT, `id=${id}\n`);
    request(`${base}/${id}/statuses`, {
      state: "in_progress",
      log_url: `${server}/${repo}/actions/runs/${run}`,
      auto_inactive: false,
    });
  } else if (action === "status") {
    const [id, state, url] = args;
    if (!/^[1-9]\d*$/.test(id) || !["success", "failure"].includes(state))
      throw new Error("Invalid deployment status");
    const body = {
      state,
      log_url: `${server}/${repo}/actions/runs/${run}`,
      auto_inactive: false,
    };
    if (state === "success") body.environment_url = url;
    request(`${base}/${id}/statuses`, body);
  } else if (action === "finish") {
    const state = env.VERIFY_OUTCOME === "success" ? "success" : "failure";
    execute(
      "status",
      [env.DEPLOYMENT_ID, state, env.DEPLOYED_URL],
      env,
      request,
      append,
    );
  } else {
    throw new Error("Unknown deployment command");
  }
}

export async function verifyProductionSite(env = process.env, options = {}) {
  const expectedOrigin = PRODUCTION_URLS[env.DEPLOYMENT_APP];
  if (!expectedOrigin) {
    throw new Error("Invalid production deployment app.");
  }
  const rawUrl = String(env.DEPLOYED_URL ?? "");
  const base = rawUrl.replace(/\/$/, "");
  if (base !== expectedOrigin) {
    throw new Error("The deployment action returned an unexpected URL.");
  }

  const expectedSha = env.ARTIFACT_SHA || env.DEPLOYMENT_SHA;
  const expectedRun = env.ARTIFACT_RUN_ID || env.GITHUB_RUN_ID;
  const expectedMetadata = metadata(
    env.RELEASE_VERSION,
    expectedSha,
    expectedRun,
    env.RELEASE_ATTEMPT,
  );
  const configPath = options.configPath ?? "www/dist/staticwebapp.config.json";
  const request = options.request ?? requestPreview;
  const sleep =
    options.sleep ??
    ((delay) => new Promise((resolve) => setTimeout(resolve, delay)));
  const append = options.append ?? fs.appendFileSync;

  let ready = false;
  for (let attempt = 1; attempt <= READINESS_ATTEMPTS; attempt += 1) {
    try {
      const response = await request(`${base}/`, 200);
      if (response.status === 200) {
        ready = true;
        break;
      }
    } catch {
      // Retry readiness until attempts are exhausted.
    }
    if (attempt < READINESS_ATTEMPTS) {
      await sleep(READINESS_DELAY_MS);
    }
  }
  if (!ready) {
    throw new Error("The deployed home page did not become ready.");
  }

  const metadataUrl = `${base}/release.json?run=${env.GITHUB_RUN_ID}-${env.RELEASE_ATTEMPT}`;
  let metadataVerified = false;
  for (let attempt = 1; attempt <= READINESS_ATTEMPTS; attempt += 1) {
    try {
      const response = await request(metadataUrl, 200, {
        "Cache-Control": "no-cache",
      });
      if (response.status === 200) {
        const parsed = JSON.parse(
          new TextDecoder("utf-8", { fatal: true }).decode(response.body),
        );
        verifyMetadata(parsed, expectedMetadata);
        metadataVerified = true;
        break;
      }
    } catch {
      // Retry until the live CDN serves the newly stamped release.json.
    }
    if (attempt < READINESS_ATTEMPTS) {
      await sleep(READINESS_DELAY_MS);
    }
  }
  if (!metadataVerified) {
    throw new Error(
      "Live release metadata did not match the deployed artifact.",
    );
  }

  const home = await request(`${base}/`, 200, { "Cache-Control": "no-cache" });
  if (home.status !== 200) {
    throw new Error("The deployed home page did not return 200.");
  }
  const homeHtml = new TextDecoder("utf-8", { fatal: true }).decode(home.body);
  if (!/<title>[^<]*Jamula/i.test(homeHtml)) {
    throw new Error("The deployed home page has an unexpected title.");
  }
  assertLiveSecurityHeaders(configPath, home.headers);

  const robots = await request(`${base}/robots.txt`, 200);
  if (robots.status !== 200) {
    throw new Error("The deployed robots.txt did not return 200.");
  }
  const robotsMime = String(robots.headers["content-type"] ?? "")
    .split(";")[0]
    .trim()
    .toLowerCase();
  if (robotsMime !== "text/plain") {
    throw new Error("Unexpected robots.txt Content-Type.");
  }

  const missing = await request(`${base}/__jamula_missing_route__`, 404);
  if (missing.status !== 404) {
    throw new Error("The deployed missing route did not return 404.");
  }
  const missingHtml = new TextDecoder("utf-8", { fatal: true }).decode(
    missing.body,
  );
  if (!/Page not found/i.test(missingHtml)) {
    throw new Error("The deployed site did not serve the expected 404 page.");
  }

  const summary = [
    "### Verified Azure deployment",
    `- Release: \`v${env.RELEASE_VERSION}\``,
    `- Revision: \`${expectedSha}\``,
    `- Artifact digest: \`${env.ARTIFACT_DIGEST}\``,
    `- URL: ${rawUrl}`,
    "- Configuration: CSP, framing, MIME, referrer, permissions, 404 response",
    "- Azure platform: TLS/HSTS",
    "",
  ].join("\n");
  append(env.GITHUB_STEP_SUMMARY, summary);
}

export async function verifyLiveHostsMetadata(env = process.env, options = {}) {
  const expectedSha = env.ARTIFACT_SHA || env.DEPLOYMENT_SHA;
  const expectedRun = env.ARTIFACT_RUN_ID || env.GITHUB_RUN_ID;
  const expectedMetadata = metadata(
    env.RELEASE_VERSION,
    expectedSha,
    expectedRun,
    env.RELEASE_ATTEMPT,
  );
  const customHosts = env.CUSTOM_HOSTS
    ? env.CUSTOM_HOSTS.trim().split(/\s+/).filter(Boolean)
    : CUSTOM_PRODUCTION_URLS;
  const hosts = options.hosts ?? [
    env.NET_URL || PRODUCTION_URLS.net,
    env.COM_URL || PRODUCTION_URLS.com,
    ...customHosts,
  ];
  const request = options.request ?? requestPreview;
  const sleep =
    options.sleep ??
    ((delay) => new Promise((resolve) => setTimeout(resolve, delay)));

  for (const host of hosts) {
    const base = host.replace(/\/$/, "");
    const metadataUrl = `${base}/release.json?run=${env.GITHUB_RUN_ID}-${env.RELEASE_ATTEMPT}`;
    let matched = false;
    for (let attempt = 1; attempt <= READINESS_ATTEMPTS; attempt += 1) {
      try {
        const response = await request(metadataUrl, 200, {
          "Cache-Control": "no-cache",
        });
        if (response.status === 200) {
          const parsed = JSON.parse(
            new TextDecoder("utf-8", { fatal: true }).decode(response.body),
          );
          verifyMetadata(parsed, expectedMetadata);
          matched = true;
          break;
        }
      } catch {
        // Retry until CDN edge converges on the verified release metadata.
      }
      if (attempt < READINESS_ATTEMPTS) {
        await sleep(READINESS_DELAY_MS);
      }
    }
    if (!matched) {
      throw new Error(
        `Live host ${base} did not serve the expected release metadata.`,
      );
    }
  }
}

const VALID_OUTCOMES = new Set(["success", "failure", "skipped"]);
const VALID_RELEASE_STATES = new Set([
  "unknown",
  "absent",
  "orphan-tag",
  "published",
]);
const VERSION_PATTERN = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;
const SHA_PATTERN = /^[0-9a-f]{40}$/;

export function planDualSiteRecovery({
  targetVersion,
  targetSha,
  previousVersion = null,
  previousSha = null,
  rollbackArtifactAvailable = false,
  isRollback = false,
  netOutcome,
  comOutcome,
  publishOutcome = "skipped",
  releaseState = "unknown",
}) {
  if (
    !VERSION_PATTERN.test(targetVersion ?? "") ||
    !SHA_PATTERN.test(targetSha ?? "")
  ) {
    throw new Error("Invalid target release identity for recovery planning.");
  }
  const hasPrevVersion = previousVersion !== null;
  const hasPrevSha = previousSha !== null;
  if (hasPrevVersion !== hasPrevSha) {
    throw new Error(
      "Previous release version and SHA must both be provided or both be null.",
    );
  }
  if (
    hasPrevVersion &&
    (!VERSION_PATTERN.test(previousVersion) || !SHA_PATTERN.test(previousSha))
  ) {
    throw new Error("Invalid previous release identity for recovery planning.");
  }
  if (
    !VALID_OUTCOMES.has(netOutcome) ||
    !VALID_OUTCOMES.has(comOutcome) ||
    !VALID_OUTCOMES.has(publishOutcome)
  ) {
    throw new Error("Invalid job outcome for dual-site recovery planning.");
  }
  if (!VALID_RELEASE_STATES.has(releaseState)) {
    throw new Error("Invalid releaseState for dual-site recovery planning.");
  }
  const bothDeployed = netOutcome === "success" && comOutcome === "success";
  const failedApps = [
    ...(netOutcome !== "success" ? ["net"] : []),
    ...(comOutcome !== "success" ? ["com"] : []),
  ];
  if (isRollback) {
    if (!rollbackArtifactAvailable || releaseState !== "published") {
      throw new Error(
        "Exact-artifact rollback requires a published release with verified immutable assets.",
      );
    }
    if (publishOutcome === "success" && !bothDeployed) {
      throw new Error(
        "Release publication is prohibited when either production site did not succeed.",
      );
    }
    if (bothDeployed && publishOutcome === "success") {
      return {
        status: "converged",
        releasePublished: true,
        failedApps: [],
        recoveryAction: "none",
        changeType: null,
        rollbackAction: null,
      };
    }
    if (bothDeployed) {
      return {
        status: "publish-interrupted",
        releasePublished: true,
        failedApps: [],
        recoveryAction: "re-dispatch-rollback",
        changeType: "rollback",
        rollbackAction: "dispatch-exact-artifact-rollback",
      };
    }
    if (failedApps.length === 1) {
      return {
        status: "partial-drift",
        releasePublished: true,
        failedApps,
        recoveryAction: "re-dispatch-rollback",
        changeType: "rollback",
        rollbackAction: "dispatch-exact-artifact-rollback",
      };
    }
    return {
      status: "unverified-live-state",
      releasePublished: true,
      failedApps,
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "rollback",
      rollbackAction: "dispatch-exact-artifact-rollback",
    };
  }
  const isBaselineReuse = hasPrevVersion && targetVersion === previousVersion;
  if (
    (publishOutcome === "success" ||
      (releaseState === "published" && !isBaselineReuse)) &&
    !bothDeployed
  ) {
    throw new Error(
      "Release publication is prohibited when either production site did not succeed.",
    );
  }
  if (
    publishOutcome === "success" &&
    (releaseState === "orphan-tag" || releaseState === "absent")
  ) {
    throw new Error(
      "Observed release state contradicts a successful publish outcome.",
    );
  }
  if (releaseState === "orphan-tag") {
    return {
      status: "orphan-tag-conflict",
      releasePublished: false,
      failedApps,
      recoveryAction: "reconcile-orphan-tag-before-redispatch",
      changeType: null,
      rollbackAction: null,
    };
  }
  if (bothDeployed && publishOutcome === "success") {
    return {
      status: "converged",
      releasePublished: true,
      failedApps: [],
      recoveryAction: "none",
      changeType: null,
      rollbackAction: null,
    };
  }
  const changeType = isBaselineReuse ? "fix" : "material";
  const rollbackAction = hasPrevVersion
    ? rollbackArtifactAvailable
      ? "dispatch-exact-artifact-rollback"
      : "revert-main-and-dispatch-fix"
    : null;
  if (bothDeployed) {
    if (releaseState === "published") {
      return {
        status: "published-with-post-check-failure",
        releasePublished: true,
        failedApps: [],
        recoveryAction: "inspect-published-release-no-material-retry",
        changeType: null,
        rollbackAction,
      };
    }
    if (releaseState === "unknown") {
      return {
        status: "publish-state-unknown",
        releasePublished: null,
        failedApps: [],
        recoveryAction: "inspect-tags-and-releases-before-recovery",
        changeType: null,
        rollbackAction,
      };
    }
    return {
      status: "publish-interrupted",
      releasePublished: false,
      failedApps: [],
      recoveryAction: "re-dispatch-exact-sha",
      changeType,
      rollbackAction,
    };
  }
  const releasePublished = isBaselineReuse && releaseState === "published";
  if (failedApps.length === 1) {
    return {
      status: "partial-drift",
      releasePublished,
      failedApps,
      recoveryAction: isBaselineReuse
        ? "re-dispatch-fix"
        : hasPrevVersion
          ? "re-dispatch-material"
          : "retry-first-release-material",
      changeType,
      rollbackAction,
    };
  }
  return {
    status: "unverified-live-state",
    releasePublished,
    failedApps,
    recoveryAction: "inspect-both-apps-before-recovery",
    changeType,
    rollbackAction,
  };
}

if (import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const action = process.argv[2];
  if (action === "verify") {
    verifyProductionSite().catch((error) => {
      console.error(error.message);
      process.exitCode = 1;
    });
  } else if (action === "verify-hosts") {
    verifyLiveHostsMetadata().catch((error) => {
      console.error(error.message);
      process.exitCode = 1;
    });
  } else {
    execute(action, process.argv.slice(3));
  }
}
