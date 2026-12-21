import { appendFile, readFile } from "node:fs/promises";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

export const PROJECT = "jamula-links";
export const HOSTS = ["jamula-links.pages.dev", "s.jamula.net", "s.jamula.com"];
export const REDIRECT_PATHS = ["/spellbook", "/singapore"];
const REPOSITORY = "Jamula/Jamula-www-Website";
const SHA = /^[a-f0-9]{40}$/i;
const UUID = /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i;
const ACCOUNT = /^[a-f0-9]{32}$/i;
const DIGEST = /^[a-f0-9]{64}$/i;
const WRANGLER = "4.173.1";
const PROBE_QUERY = "?routing-check=shortlinks%2Bprobe&routing-check=2";

function requireValue(value, label) {
  if (typeof value !== "string" || value.trim() === "")
    throw new Error(`Missing ${label}.`);
  return value.trim();
}

function requireId(value, pattern, label) {
  const id = requireValue(value, label);
  if (!pattern.test(id)) throw new Error(`Invalid ${label}.`);
  return id;
}

function safeToken(value, pattern, label) {
  const text = requireId(value, pattern, label);
  let safe = "";
  for (const character of text) {
    switch (character) {
      case "0":
        safe += "0";
        break;
      case "1":
        safe += "1";
        break;
      case "2":
        safe += "2";
        break;
      case "3":
        safe += "3";
        break;
      case "4":
        safe += "4";
        break;
      case "5":
        safe += "5";
        break;
      case "6":
        safe += "6";
        break;
      case "7":
        safe += "7";
        break;
      case "8":
        safe += "8";
        break;
      case "9":
        safe += "9";
        break;
      case "a":
      case "A":
        safe += "a";
        break;
      case "b":
      case "B":
        safe += "b";
        break;
      case "c":
      case "C":
        safe += "c";
        break;
      case "d":
      case "D":
        safe += "d";
        break;
      case "e":
      case "E":
        safe += "e";
        break;
      case "f":
      case "F":
        safe += "f";
        break;
      case "-":
        safe += "-";
        break;
      default:
        throw new Error(`Invalid ${label}.`);
    }
  }
  return safe;
}

function redirectDigest(destination) {
  const value = requireValue(destination, "selected deployment redirect");
  const parsed = new URL(value);
  if (
    parsed.protocol !== "https:" ||
    !parsed.hostname ||
    parsed.username ||
    parsed.password
  ) {
    throw new Error("Unsafe selected deployment redirect.");
  }
  return safeToken(
    createHash("sha256").update(value).digest("hex"),
    DIGEST,
    "redirect digest",
  );
}

export function parseRedirects(text) {
  const redirects = new Map();
  for (const line of text.split(/\r?\n/)) {
    const rule = line.trim();
    if (!rule || rule.startsWith("#")) continue;
    const parts = rule.split(/\s+/);
    if (parts.length !== 3)
      throw new Error("Invalid short-link redirect rule.");
    const [source, destination, status] = parts;
    if (
      !source.startsWith("/") ||
      source === "/" ||
      redirects.has(source) ||
      status !== "302"
    ) {
      throw new Error(`Invalid or duplicate short-link rule: ${source}`);
    }
    const url = URL.parse(destination);
    if (
      url?.protocol !== "https:" ||
      !url.hostname ||
      url.username ||
      url.password
    ) {
      throw new Error(`Unsafe short-link destination: ${source}`);
    }
    redirects.set(source, destination);
  }
  for (const source of REDIRECT_PATHS) {
    if (!redirects.has(source))
      throw new Error(`Missing required short link: ${source}`);
  }
  return redirects;
}

export async function readRedirects(
  file = fileURLToPath(
    new URL("../../shortlinks/public/_redirects", import.meta.url),
  ),
) {
  return parseRedirects(await readFile(file, "utf8"));
}

async function requestJson(
  url,
  { token, method = "GET", fetchImpl = fetch } = {},
) {
  const response = await fetchImpl(url, {
    method,
    redirect: "error",
    headers: {
      Accept: "application/json",
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
  });
  if (!response.ok)
    throw new Error(`HTTP ${response.status} from ${new URL(url).hostname}.`);
  return response.json();
}

export async function assertMain(env, fetchImpl = fetch) {
  if (
    env.GITHUB_EVENT_NAME !== "workflow_dispatch" ||
    env.GITHUB_REF !== "refs/heads/main"
  ) {
    throw new Error(
      "Short-link production requires manual dispatch from refs/heads/main.",
    );
  }
  if (env.GITHUB_REPOSITORY !== REPOSITORY)
    throw new Error("Unexpected GitHub repository.");
  const sha = requireId(env.GITHUB_SHA, SHA, "dispatch SHA");
  const token = requireValue(env.GH_TOKEN, "GitHub token");
  const result = await requestJson(
    `https://api.github.com/repos/${REPOSITORY}/git/ref/heads/main`,
    { token, fetchImpl },
  );
  if (result.object?.sha !== sha)
    throw new Error("Dispatch SHA is not the current protected main head.");
  return sha;
}

async function cloudflare(
  env,
  suffix = "",
  { method = "GET", fetchImpl = fetch } = {},
) {
  const account = requireId(
    env.CLOUDFLARE_ACCOUNT_ID,
    ACCOUNT,
    "Cloudflare account ID",
  );
  const token = requireValue(
    env.CLOUDFLARE_API_TOKEN,
    "Cloudflare Pages token",
  );
  const url = `https://api.cloudflare.com/client/v4/accounts/${account}/pages/projects/${PROJECT}${suffix}`;
  const data = await requestJson(url, { token, method, fetchImpl });
  if (data.success !== true || !data.result) {
    throw new Error(
      `Cloudflare Pages rejected ${method} ${suffix || "project"}.`,
    );
  }
  return data;
}

export function assertProject(project) {
  if (project.name !== PROJECT || project.production_branch !== "main") {
    throw new Error(
      "Cloudflare project or production branch does not match the manual main contract.",
    );
  }
  const domains = Array.isArray(project.domains)
    ? project.domains.map((entry) =>
        typeof entry === "string"
          ? entry
          : (entry?.name ?? entry?.domain ?? entry?.hostname),
      )
    : [];
  for (const domain of HOSTS.slice(1)) {
    if (!domains.includes(domain))
      throw new Error(
        `Existing Cloudflare custom domain is missing: ${domain}`,
      );
  }
  if (project.source != null) {
    const config = project.source.config;
    if (
      !["github", "gitlab"].includes(project.source.type) ||
      config?.production_deployments_enabled !== false ||
      (config.deployments_enabled !== false &&
        config.preview_deployment_setting !== "none")
    ) {
      throw new Error(
        "Disable automatic Cloudflare production and preview Git deployments before manual publication.",
      );
    }
  }
  return project;
}

export async function listDeployments(env, fetchImpl = fetch) {
  const deployments = [];
  for (let page = 1; page <= 10; page++) {
    const data = await cloudflare(
      env,
      `/deployments?page=${page}&per_page=100`,
      { fetchImpl },
    );
    if (!Array.isArray(data.result))
      throw new Error("Cloudflare returned an invalid deployment list.");
    deployments.push(...data.result);
    if (data.result.length < 100 || data.result_info?.total_pages === page)
      return deployments;
    if (
      Number.isInteger(data.result_info?.total_pages) &&
      page >= data.result_info.total_pages
    )
      return deployments;
  }
  throw new Error(
    "Cloudflare deployment history exceeded the safe pagination limit.",
  );
}

function successfulDeployment(entry) {
  return (
    entry?.environment === "production" &&
    entry.is_skipped !== true &&
    entry.latest_stage?.status === "success" &&
    UUID.test(entry.id ?? "")
  );
}

export function currentDeployment(project) {
  const canonical = project.canonical_deployment;
  if (!successfulDeployment(canonical))
    throw new Error(
      "Cloudflare did not report a successful canonical production deployment.",
    );
  return canonical;
}

async function deploymentRedirect(deployment, fetchImpl, sleep) {
  const url = new URL(requireValue(deployment.url, "selected deployment URL"));
  if (
    url.protocol !== "https:" ||
    url.username ||
    url.password ||
    (url.hostname !== `${PROJECT}.pages.dev` &&
      !url.hostname.endsWith(`.${PROJECT}.pages.dev`))
  ) {
    throw new Error(
      "Selected deployment URL is outside the Cloudflare Pages project.",
    );
  }
  const response = await getLive(
    new URL("/spellbook", url).href,
    fetchImpl,
    sleep,
  );
  const destination = response.headers.get("location");
  if (response.status !== 302 || !destination) {
    throw new Error(
      "Selected deployment did not return the expected /spellbook redirect.",
    );
  }
  const parsed = new URL(destination);
  if (
    parsed.protocol !== "https:" ||
    !parsed.hostname ||
    parsed.username ||
    parsed.password
  ) {
    throw new Error(
      "Selected deployment returned an unsafe /spellbook redirect.",
    );
  }
  return redirectDigest(destination);
}

export async function preflight(env, fetchImpl = fetch, sleep) {
  const project = (await cloudflare(env, "", { fetchImpl })).result;
  assertProject(project);
  const current = currentDeployment(project);
  if (
    env.EXPECTED_CURRENT_DEPLOYMENT_ID &&
    env.EXPECTED_CURRENT_DEPLOYMENT_ID !== current.id
  ) {
    throw new Error(
      "Cloudflare production changed since the owner selected this rollback.",
    );
  }
  const result = {
    current_deployment_id: safeToken(current.id, UUID, "current deployment ID"),
    project: PROJECT,
    environment: "production",
    sha: requireId(env.GITHUB_SHA, SHA, "dispatch SHA"),
  };
  if (env.CHANGE_TYPE === "rollback") {
    const target = requireId(
      env.ROLLBACK_DEPLOYMENT_ID,
      UUID,
      "rollback deployment ID",
    );
    const deployments = await listDeployments(env, fetchImpl);
    const match = deployments.find(
      (entry) => entry.id === target && successfulDeployment(entry),
    );
    if (!match)
      throw new Error(
        "Rollback target is not a retained successful production deployment.",
      );
    result.rollback_deployment_id = safeToken(
      target,
      UUID,
      "rollback deployment ID",
    );
    result.rollback_redirect_sha256 = await deploymentRedirect(
      match,
      fetchImpl,
      sleep,
    );
  } else if (env.CHANGE_TYPE !== "deploy") {
    throw new Error("Invalid short-link change type.");
  }
  return result;
}

export async function rollback(env, fetchImpl = fetch, sleep) {
  const selection = await preflight(
    { ...env, CHANGE_TYPE: "rollback" },
    fetchImpl,
    sleep,
  );
  const data = await cloudflare(
    env,
    `/deployments/${selection.rollback_deployment_id}/rollback`,
    {
      method: "POST",
      fetchImpl,
    },
  );
  if (!UUID.test(data.result.id ?? ""))
    throw new Error("Cloudflare returned an invalid rollback deployment ID.");
  return {
    ...selection,
    restored_deployment_id: safeToken(
      data.result.id,
      UUID,
      "restored deployment ID",
    ),
  };
}

export function upload(env, runCommand = spawnSync) {
  if (env.GITHUB_REF !== "refs/heads/main" || env.CHANGE_TYPE !== "deploy") {
    throw new Error(
      "Wrangler upload requires a deploy dispatch from refs/heads/main.",
    );
  }
  const sha = requireId(env.GITHUB_SHA, SHA, "dispatch SHA");
  const account = requireId(
    env.CLOUDFLARE_ACCOUNT_ID,
    ACCOUNT,
    "Cloudflare account ID",
  );
  const token = requireValue(
    env.CLOUDFLARE_API_TOKEN,
    "Cloudflare Pages token",
  );
  const args = [
    "--yes",
    `wrangler@${WRANGLER}`,
    "pages",
    "deploy",
    "shortlinks/public",
    `--project-name=${PROJECT}`,
    "--branch=main",
    `--commit-hash=${sha}`,
  ];
  const result = runCommand(
    process.platform === "win32" ? "npx.cmd" : "npx",
    args,
    {
      cwd: fileURLToPath(new URL("../../", import.meta.url)),
      env: {
        ...process.env,
        CLOUDFLARE_ACCOUNT_ID: account,
        CLOUDFLARE_API_TOKEN: token,
      },
      stdio: "inherit",
      shell: process.platform === "win32",
    },
  );
  if (result.error) throw result.error;
  if (result.status !== 0)
    throw new Error(
      `Wrangler upload failed (${result.status ?? "no exit status"}).`,
    );
}

async function getLive(
  url,
  fetchImpl,
  sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
) {
  for (let attempt = 0; ; attempt++) {
    try {
      const response = await fetchImpl(url, {
        redirect: "manual",
        signal: AbortSignal.timeout(10000),
      });
      if (![429, 500, 502, 503, 504].includes(response.status) || attempt === 2)
        return response;
    } catch {
      if (attempt === 2) {
        const { hostname, pathname } = new URL(url);
        throw new Error(`Short-link request failed for ${hostname}${pathname}.`);
      }
    }
    await sleep(1000 * (attempt + 1));
  }
}

export async function verifyLive(
  mode,
  redirects,
  {
    fetchImpl = fetch,
    sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    rollbackRedirectSha256,
  } = {},
) {
  if (!["deploy", "rollback"].includes(mode))
    throw new Error("Invalid short-link verification mode.");
  if (mode === "rollback") {
    rollbackRedirectSha256 = safeToken(
      rollbackRedirectSha256,
      DIGEST,
      "selected deployment redirect digest",
    );
  }
  for (const host of HOSTS) {
    if (mode === "deploy") {
      const root = await getLive(`https://${host}/`, fetchImpl, sleep);
      if (root.status !== 200)
        throw new Error(`Short-link index did not return 200 on ${host}/.`);
      const html = await root.text().catch(() => {
        throw new Error(`Short-link index could not be read on ${host}/.`);
      });
      if (
        !/<meta name="robots" content="noindex,nofollow">/i.test(html) ||
        !/<title>Jamula short links<\/title>/i.test(html) ||
        !/<a href="\/spellbook">/i.test(html) ||
        /\bhref\s*=\s*["']?\/singapore\b/i.test(html)
      ) {
        throw new Error(
          `Unexpected short-link index content on ${host}/.`,
        );
      }
    }
    for (const source of mode === "deploy" ? REDIRECT_PATHS : ["/spellbook"]) {
      const response = await getLive(
        `https://${host}${source}`,
        fetchImpl,
        sleep,
      );
      if (
        response.status !== 302 ||
        (mode === "rollback"
          ? redirectDigest(response.headers.get("location")) !==
            rollbackRedirectSha256
          : response.headers.get("location") !== redirects.get(source))
      ) {
        throw new Error(`Unexpected short-link redirect for ${host}${source}.`);
      }
      if (mode === "deploy") {
        const expected = new URL(redirects.get(source));
        expected.search += expected.search
          ? `&${PROBE_QUERY.slice(1)}`
          : PROBE_QUERY;
        const probe = await getLive(
          `https://${host}${source}${PROBE_QUERY}`,
          fetchImpl,
          sleep,
        );
        if (probe.status !== 302)
          throw new Error(
            `Unexpected short-link probe status for ${host}${source}.`,
          );
        if (probe.headers.get("location") !== expected.href)
          throw new Error(
            `Unexpected short-link destination or query preservation for ${host}${source}.`,
          );
      }
    }
  }
}

async function output(values, file) {
  if (file)
    await appendFile(
      file,
      Object.entries(safeOutputs(values))
        .map(([key, value]) => `${key}=${value}`)
        .join("\n") + "\n",
    );
}

function safeOutputs(values) {
  const safe = {};
  for (const [key, value] of Object.entries(values)) {
    if (key === "project") {
      if (value !== PROJECT) throw new Error("Invalid output project.");
      safe.project = PROJECT;
    } else if (key === "environment") {
      if (value !== "production")
        throw new Error("Invalid output environment.");
      safe.environment = "production";
    } else if (key === "sha") {
      safe.sha = safeToken(value, SHA, "dispatch SHA");
    } else if (key === "rollback_redirect_sha256") {
      safe.rollback_redirect_sha256 = safeToken(
        value,
        DIGEST,
        "redirect digest",
      );
    } else if (
      [
        "current_deployment_id",
        "rollback_deployment_id",
        "restored_deployment_id",
      ].includes(key)
    ) {
      safe[key] = safeToken(value, UUID, key);
    } else {
      throw new Error("Unknown short-link output field.");
    }
  }
  return safe;
}

async function recordPreflight(result, env) {
  const safe = safeOutputs(result);
  const summary =
    [
      "## Short-link production preflight",
      `- SHA: \`${safe.sha}\``,
      `- Project: \`${safe.project}\``,
      `- Environment: \`${safe.environment}\``,
      `- Prior production deployment: \`${safe.current_deployment_id}\``,
      ...(safe.rollback_deployment_id
        ? [`- Rollback target: \`${safe.rollback_deployment_id}\``]
        : []),
      ...(safe.rollback_redirect_sha256
        ? [
            `- Selected deployment redirect SHA-256: \`${safe.rollback_redirect_sha256}\``,
          ]
        : []),
    ].join("\n") + "\n";
  if (env.GITHUB_STEP_SUMMARY)
    await appendFile(env.GITHUB_STEP_SUMMARY, summary);
  console.log(summary.trimEnd());
}

export async function run(
  args,
  env = process.env,
  fetchImpl = fetch,
  sleep,
  runCommand = spawnSync,
) {
  const [command] = args;
  if (command === "gate") return assertMain(env, fetchImpl);
  if (command === "preflight") {
    const result = await preflight(env, fetchImpl, sleep);
    await output(result, env.GITHUB_OUTPUT);
    await recordPreflight(result, env);
    return result;
  }
  if (command === "upload") return upload(env, runCommand);
  if (command === "rollback") {
    const result = await rollback(env, fetchImpl, sleep);
    await output(result, env.GITHUB_OUTPUT);
    return result;
  }
  if (command === "verify")
    return verifyLive(env.CHANGE_TYPE, await readRedirects(), {
      fetchImpl,
      sleep,
      rollbackRedirectSha256: env.EXPECTED_ROLLBACK_REDIRECT_SHA256,
    });
  if (command === "monitor")
    return verifyLive("deploy", await readRedirects(), { fetchImpl, sleep });
  throw new Error(
    "Usage: shortlinks.mjs gate|preflight|upload|rollback|verify|monitor",
  );
}

if (
  process.argv[1] &&
  pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url
) {
  run(process.argv.slice(2)).catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
