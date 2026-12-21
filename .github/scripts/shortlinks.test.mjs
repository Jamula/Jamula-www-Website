import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import {
  HOSTS,
  PROJECT,
  assertMain,
  assertProject,
  currentDeployment,
  listDeployments,
  parseRedirects,
  preflight,
  readRedirects,
  rollback,
  run,
  upload,
  verifyLive,
} from "./shortlinks.mjs";

const account = "0123456789abcdef0123456789abcdef";
const token = "fixture-token";
const sha = "a".repeat(40);
const oldId = "11111111-1111-4111-8111-111111111111";
const targetId = "22222222-2222-4222-8222-222222222222";
const oldRedirect = "https://old.example/";
const digest = (value) => createHash("sha256").update(value).digest("hex");
const oldRedirectHash = digest(oldRedirect);
const baseEnv = {
  GITHUB_EVENT_NAME: "workflow_dispatch",
  GITHUB_REF: "refs/heads/main",
  GITHUB_SHA: sha,
  GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
  GH_TOKEN: "github-fixture",
  CLOUDFLARE_ACCOUNT_ID: account,
  CLOUDFLARE_API_TOKEN: token,
  CHANGE_TYPE: "deploy",
};
const project = {
  name: PROJECT,
  production_branch: "main",
  domains: ["s.jamula.net", "s.jamula.com"],
  canonical_deployment: {
    id: oldId,
    environment: "production",
    is_skipped: false,
    latest_stage: { status: "success" },
  },
  source: {
    type: "github",
    config: {
      production_deployments_enabled: false,
      preview_deployment_setting: "none",
    },
  },
};
const deployment = (
  id,
  date = "2026-12-18T00:00:00Z",
  environment = "production",
) => ({
  id,
  environment,
  created_on: date,
  is_skipped: false,
  latest_stage: { status: "success" },
  url: `https://${id}.jamula-links.pages.dev`,
});
const response = (data, status = 200) => ({
  status,
  ok: status >= 200 && status < 300,
  json: async () => data,
  headers: new Headers(),
  text: async () => String(data),
});
const cloudflare =
  (overrides = {}) =>
  async (url, options = {}) => {
    const parsed = new URL(url);
    if (parsed.hostname.endsWith(`.${PROJECT}.pages.dev`)) {
      assert.equal(options.redirect, "manual");
      if (overrides.rollbackResponse) return overrides.rollbackResponse;
      return {
        status: 302,
        headers: new Headers({
          location: overrides.rollbackRedirect ?? oldRedirect,
        }),
      };
    }
    assert.equal(parsed.hostname, "api.cloudflare.com");
    assert.equal(options.headers.Authorization, `Bearer ${token}`);
    if (parsed.pathname.endsWith(`/${PROJECT}`))
      return response({ success: true, result: overrides.project ?? project });
    if (parsed.pathname.endsWith("/deployments"))
      return response({
        success: true,
        result: overrides.deployments ?? [deployment(oldId)],
        result_info: overrides.info ?? { total_pages: 1 },
      });
    if (parsed.pathname.endsWith("/rollback")) {
      assert.equal(options.method, "POST");
      return response({
        success: true,
        result: { id: overrides.rollbackId ?? targetId },
      });
    }
    throw new Error(`Unexpected URL ${url}`);
  };

test("redirect parser preserves exact destinations and rejects unsafe or duplicate rules", async () => {
  const redirects = await readRedirects();
  assert.deepEqual([...redirects.keys()], ["/spellbook", "/singapore"]);
  assert.equal(redirects.get("/spellbook"), "https://spellbook-ag4.pages.dev/");
  assert.throws(
    () => parseRedirects("/spellbook https://example.com 301"),
    /Invalid/,
  );
  assert.throws(
    () =>
      parseRedirects(
        "/spellbook https://example.com 302\n/spellbook https://example.com 302",
      ),
    /duplicate/,
  );
  assert.throws(
    () => parseRedirects("/spellbook http://example.com 302"),
    /Unsafe/,
  );
  assert.throws(
    () => parseRedirects("/spellbook https://user@example.com 302"),
    /Unsafe/,
  );
  assert.throws(
    () => parseRedirects("/spellbook invalid-fixture-destination 302"),
    { message: "Unsafe short-link destination: /spellbook" },
  );
  assert.throws(
    () => parseRedirects("/spellbook https://example.com 302"),
    /Missing required/,
  );
  assert.throws(() => parseRedirects("bad"), /Invalid short-link/);
});

test("gate requires manual dispatch, protected main and the current repository SHA", async () => {
  const fetch = async (url, options) => {
    assert.equal(
      url,
      "https://api.github.com/repos/Jamula/Jamula-www-Website/git/ref/heads/main",
    );
    assert.equal(options.headers.Authorization, "Bearer github-fixture");
    return response({ object: { sha } });
  };
  assert.equal(await assertMain(baseEnv, fetch), sha);
  for (const change of [
    { GITHUB_EVENT_NAME: "push" },
    { GITHUB_REF: "refs/heads/topic" },
    { GITHUB_REPOSITORY: "other/repo" },
    { GITHUB_SHA: "bad" },
    { GH_TOKEN: "" },
  ])
    await assert.rejects(
      assertMain({ ...baseEnv, ...change }, fetch),
      /requires|Unexpected|Invalid|Missing/,
    );
  await assert.rejects(
    assertMain({ ...baseEnv, GITHUB_SHA: "b".repeat(40) }, fetch),
    /not the current/,
  );
  await assert.rejects(
    assertMain(baseEnv, async () => response({}, 403)),
    /HTTP 403/,
  );
});

test("project gate preserves custom domains and requires disabled Git auto-publishing", () => {
  assert.equal(assertProject(project), project);
  assert.equal(assertProject({ ...project, source: null }).name, PROJECT);
  assert.doesNotThrow(() =>
    assertProject({
      ...project,
      source: null,
      domains: HOSTS.slice(1).map((name) => ({ name })),
    }),
  );
  assert.doesNotThrow(() =>
    assertProject({
      ...project,
      source: {
        type: "github",
        config: {
          production_deployments_enabled: false,
          deployments_enabled: false,
        },
      },
    }),
  );
  for (const change of [
    { name: "other" },
    { production_branch: "other" },
    { domains: ["s.jamula.net"] },
    { source: { type: "other" } },
    { source: { type: "github", config: {} } },
    {
      source: {
        type: "github",
        config: {
          production_deployments_enabled: true,
          preview_deployment_setting: "none",
        },
      },
    },
    {
      source: {
        type: "github",
        config: {
          production_deployments_enabled: false,
          preview_deployment_setting: "all",
        },
      },
    },
  ])
    assert.throws(
      () => assertProject({ ...project, ...change }),
      /Cloudflare|domain|production/,
    );
});

test("Cloudflare pagination and production selection are bounded and fail closed", async () => {
  const full = Array.from({ length: 100 }, (_, i) => ({ id: `preview-${i}` }));
  let calls = 0;
  const fetch = async (url) => {
    calls++;
    if (new URL(url).searchParams.get("page") === "1")
      return response({
        success: true,
        result: full,
        result_info: { total_pages: 2 },
      });
    return response({ success: true, result: [deployment(oldId)] });
  };
  assert.equal((await listDeployments(baseEnv, fetch)).length, 101);
  assert.equal(calls, 2);
  await assert.rejects(
    listDeployments(baseEnv, async () =>
      response({ success: true, result: full }),
    ),
    /pagination limit/,
  );
  await assert.rejects(
    listDeployments(baseEnv, async () =>
      response({ success: true, result: {} }),
    ),
    /invalid deployment/,
  );
  await assert.rejects(
    listDeployments({ ...baseEnv, CLOUDFLARE_ACCOUNT_ID: "bad" }, fetch),
    /Invalid Cloudflare/,
  );
  await assert.rejects(
    listDeployments({ ...baseEnv, CLOUDFLARE_API_TOKEN: "" }, fetch),
    /Missing Cloudflare/,
  );
  await assert.rejects(
    listDeployments(baseEnv, async () =>
      response({ success: false, result: null }),
    ),
    /rejected/,
  );
  assert.equal(
    currentDeployment({
      canonical_deployment: deployment(targetId, "2026-12-17T00:00:00Z"),
    }).id,
    targetId,
  );
  assert.throws(
    () =>
      currentDeployment({
        canonical_deployment: deployment(oldId, undefined, "preview"),
      }),
    /canonical production/,
  );
  assert.throws(() => currentDeployment({}), /canonical production/);
});

test("preflight records the current ID and only accepts retained successful production rollback targets", async () => {
  const fetch = cloudflare({
    deployments: [
      deployment(oldId),
      deployment(targetId, "2026-12-19T00:00:00Z"),
    ],
  });
  assert.deepEqual(await preflight(baseEnv, fetch), {
    current_deployment_id: oldId,
    project: PROJECT,
    environment: "production",
    sha,
  });
  assert.deepEqual(
    await preflight(
      {
        ...baseEnv,
        CHANGE_TYPE: "rollback",
        ROLLBACK_DEPLOYMENT_ID: targetId,
        EXPECTED_CURRENT_DEPLOYMENT_ID: oldId,
      },
      fetch,
    ),
    {
      current_deployment_id: oldId,
      rollback_deployment_id: targetId,
      rollback_redirect_sha256: oldRedirectHash,
      project: PROJECT,
      environment: "production",
      sha,
    },
  );
  await assert.rejects(
    preflight({ ...baseEnv, CHANGE_TYPE: "wrong" }, fetch),
    /Invalid short-link/,
  );
  await assert.rejects(
    preflight({ ...baseEnv, EXPECTED_CURRENT_DEPLOYMENT_ID: targetId }, fetch),
    /changed/,
  );
  await assert.rejects(
    preflight(
      { ...baseEnv, CHANGE_TYPE: "rollback", ROLLBACK_DEPLOYMENT_ID: "bad" },
      fetch,
    ),
    /Invalid rollback/,
  );
  await assert.rejects(
    preflight(
      {
        ...baseEnv,
        CHANGE_TYPE: "rollback",
        ROLLBACK_DEPLOYMENT_ID: "33333333-3333-4333-8333-333333333333",
      },
      fetch,
    ),
    /not a retained/,
  );
  for (const [target, responseOverride, message] of [
    [
      { ...deployment(targetId), url: "https://evil.example/" },
      undefined,
      /outside the Cloudflare Pages project/,
    ],
    [
      {
        ...deployment(targetId),
        url: "https://user@target.jamula-links.pages.dev",
      },
      undefined,
      /outside the Cloudflare Pages project/,
    ],
    [deployment(targetId), response("", 200), /expected \/spellbook redirect/],
    [
      deployment(targetId),
      { status: 302, headers: new Headers() },
      /expected \/spellbook redirect/,
    ],
    [
      deployment(targetId),
      {
        status: 302,
        headers: new Headers({ location: "http://unsafe.example/" }),
      },
      /unsafe \/spellbook redirect/,
    ],
  ]) {
    await assert.rejects(
      preflight(
        {
          ...baseEnv,
          CHANGE_TYPE: "rollback",
          ROLLBACK_DEPLOYMENT_ID: targetId,
        },
        cloudflare({
          deployments: [target],
          rollbackResponse: responseOverride,
        }),
        async () => {},
      ),
      message,
    );
  }
});

test("rollback posts only to the validated target and emits safe output", async () => {
  const dir = await mkdtemp(path.join(os.tmpdir(), "jamula-shortlinks-"));
  const output = path.join(dir, "output");
  const summary = path.join(dir, "summary");
  try {
    const env = {
      ...baseEnv,
      CHANGE_TYPE: "rollback",
      ROLLBACK_DEPLOYMENT_ID: targetId,
      GITHUB_OUTPUT: output,
      GITHUB_STEP_SUMMARY: summary,
    };
    const fetch = cloudflare({
      deployments: [
        deployment(oldId),
        deployment(targetId, "2026-12-19T00:00:00Z"),
      ],
    });
    const result = await run(["rollback"], env, fetch);
    assert.equal(result.restored_deployment_id, targetId);
    assert.equal(result.rollback_redirect_sha256, oldRedirectHash);
    assert.match(
      await readFile(output, "utf8"),
      new RegExp(`rollback_deployment_id=${targetId}`),
    );
    await assert.rejects(
      rollback(
        env,
        cloudflare({
          deployments: [
            deployment(oldId),
            deployment(targetId, "2026-12-17T00:00:00Z"),
          ],
          rollbackId: "invalid",
        }),
      ),
      /invalid rollback/,
    );
    await assert.rejects(run(["unknown"], env, fetch), /Usage/);
    const gate = await run(["gate"], baseEnv, async () =>
      response({ object: { sha } }),
    );
    assert.equal(gate, sha);
    assert.deepEqual(
      await run(["preflight"], { ...baseEnv, GITHUB_OUTPUT: output }, fetch),
      {
        current_deployment_id: oldId,
        project: PROJECT,
        environment: "production",
        sha,
      },
    );
    assert.deepEqual(await run(["preflight"], baseEnv, fetch), {
      current_deployment_id: oldId,
      project: PROJECT,
      environment: "production",
      sha,
    });
    const recorded = await run(
      ["preflight"],
      { ...baseEnv, GITHUB_STEP_SUMMARY: summary },
      fetch,
    );
    assert.equal(recorded.current_deployment_id, oldId);
    const summaryText = await readFile(summary, "utf8");
    assert.match(summaryText, new RegExp(`SHA: \`${sha}\``));
    assert.match(summaryText, /Project: `jamula-links`/);
    assert.match(summaryText, /Environment: `production`/);
    assert.match(
      summaryText,
      new RegExp(`Prior production deployment: \`${oldId}\``),
    );
    assert.doesNotMatch(summaryText, /https:\/\/old\.example/);
    await run(
      ["preflight"],
      {
        ...baseEnv,
        CHANGE_TYPE: "rollback",
        ROLLBACK_DEPLOYMENT_ID: targetId,
        GITHUB_STEP_SUMMARY: summary,
      },
      fetch,
      async () => {},
    );
    const rollbackSummary = await readFile(summary, "utf8");
    assert.match(rollbackSummary, new RegExp(oldRedirectHash));
    assert.doesNotMatch(rollbackSummary, /https:\/\/old\.example/);
  } finally {
    await rm(dir, { recursive: true, force: true });
  }
});

const healthyIndex =
  '<title>Jamula short links</title><meta name="robots" content="noindex,nofollow"><a href="/spellbook">Spellbook</a>';

function healthyLiveResponse({ pathname, search }, redirects) {
  if (pathname === "/") return response(healthyIndex);
  const location = new URL(redirects.get(pathname));
  const suffix = location.search && search ? `&${search.slice(1)}` : search;
  location.search += suffix;
  return { status: 302, headers: new Headers({ location: location.href }) };
}

test("live verification checks exact redirects without following and retries only transient failures", async () => {
  const redirects = await readRedirects();
  const calls = [];
  const fetch = async (url, options) => {
    calls.push([url, options.redirect]);
    return healthyLiveResponse(new URL(url), redirects);
  };
  await verifyLive("deploy", redirects, {
    fetchImpl: fetch,
    sleep: async () => {},
  });
  assert.equal(calls.length, 15);
  assert.ok(calls.every(([, redirect]) => redirect === "manual"));
  calls.length = 0;
  await verifyLive("rollback", redirects, {
    fetchImpl: fetch,
    sleep: async () => {},
    rollbackRedirectSha256: digest(redirects.get("/spellbook")),
  });
  assert.equal(calls.length, 3);
  assert.ok(calls.every(([url]) => new URL(url).pathname === "/spellbook"));
  await assert.rejects(verifyLive("invalid", redirects), /Invalid short-link/);
  await assert.rejects(
    verifyLive("deploy", redirects, {
      fetchImpl: async () => response("", 404),
    }),
    /index did not/,
  );
  await assert.rejects(
    verifyLive("deploy", redirects, {
      fetchImpl: async () =>
        response(`${healthyIndex}<a href='/singapore'>private</a>`),
    }),
    /Unexpected short-link index content/,
  );
  await assert.rejects(
    verifyLive("rollback", redirects, {
      fetchImpl: async () => ({
        status: 302,
        headers: new Headers({ location: "https://wrong.example/" }),
      }),
      rollbackRedirectSha256: digest(redirects.get("/spellbook")),
    }),
    /Unexpected/,
  );
  await assert.rejects(
    verifyLive("rollback", redirects, { fetchImpl: fetch }),
    /Missing selected deployment redirect digest/,
  );
  await assert.rejects(
    verifyLive("rollback", redirects, {
      fetchImpl: fetch,
      rollbackRedirectSha256: "http://unsafe.example/",
    }),
    /Invalid selected deployment redirect digest/,
  );
  let attempts = 0;
  await assert.rejects(
    verifyLive("rollback", redirects, {
      fetchImpl: async () => {
        attempts++;
        return response("", 503);
      },
      sleep: async () => {},
      rollbackRedirectSha256: digest(redirects.get("/spellbook")),
    }),
    /Unexpected/,
  );
  assert.equal(attempts, 3);
  attempts = 0;
  await assert.rejects(
    verifyLive("rollback", redirects, {
      fetchImpl: async () => {
        attempts++;
        throw new Error("offline");
      },
      sleep: async () => {},
      rollbackRedirectSha256: digest(redirects.get("/spellbook")),
    }),
    { message: `Short-link request failed for ${HOSTS[0]}/spellbook.` },
  );
  assert.equal(attempts, 3);
  attempts = 0;
  await verifyLive("rollback", redirects, {
    fetchImpl: async (url) => {
      if (++attempts === 1) return response("", 429);
      return {
        status: 302,
        headers: new Headers({
          location: redirects.get(new URL(url).pathname),
        }),
      };
    },
    sleep: async () => {},
    rollbackRedirectSha256: digest(redirects.get("/spellbook")),
  });
  assert.equal(attempts, 4);
});

test("drift verification reports one failing origin without leaking destinations, bodies or query values", async () => {
  const host = HOSTS.at(-1);
  const privateLocation = "https://private.example/hidden?invite=fixture-value";
  const redirects = new Map([
    ["/spellbook", "https://public.example/"],
    ["/singapore", privateLocation],
  ]);
  const trip = "/singapore";
  const tripResponse = (location) => ({
    status: 302,
    headers: new Headers({ location }),
  });
  const cases = [
    ["/", false, () => response(privateLocation),
      `Unexpected short-link index content on ${host}/.`],
    ["/", false, () => ({
      status: 200,
      text: async () => { throw new Error(privateLocation); },
    }), `Short-link index could not be read on ${host}/.`],
    [trip, false, () => response("", 301),
      `Unexpected short-link redirect for ${host}${trip}.`],
    [trip, false, () => tripResponse("https://changed.example/"),
      `Unexpected short-link redirect for ${host}${trip}.`],
    [trip, true, () => response("", 404),
      `Unexpected short-link probe status for ${host}${trip}.`],
    [trip, true, () => tripResponse(privateLocation),
      `Unexpected short-link destination or query preservation for ${host}${trip}.`],
    [trip, true, (url) => { throw new Error(`${url.href} ${privateLocation}`); },
      `Short-link request failed for ${host}${trip}.`],
  ];
  const fetched = [];
  function verify(fixture) {
    fetched.length = 0;
    return verifyLive("deploy", redirects, {
      fetchImpl: async (url, options) => {
        const parsed = new URL(url);
        fetched.push([parsed.hostname, parsed.pathname, options.redirect, parsed.search]);
        return fixture(parsed);
      },
      sleep: async () => {},
    });
  }
  await verify((url) => healthyLiveResponse(url, redirects));
  assert.deepEqual(
    fetched.filter(([, , , search]) => search).map(([origin, route]) => [origin, route]),
    HOSTS.flatMap((origin) => [[origin, "/spellbook"], [origin, trip]]),
  );
  for (const [path, useProbe, failure, message] of cases) {
    await assert.rejects(
      verify((url) =>
        url.hostname === host && url.pathname === path && Boolean(url.search) === useProbe
          ? failure(url)
          : healthyLiveResponse(url, redirects)),
      { message },
    );
    assert.deepEqual([...new Set(fetched.map(([origin]) => origin))], HOSTS);
    assert.ok(fetched.every(([, , redirect]) => redirect === "manual"));
  }
});

test("rollback verifies the selected deployment destination rather than the current checkout", async () => {
  const checkout = new Map([["/spellbook", "https://new.example/"]]);
  const fetch = async () => ({
    status: 302,
    headers: new Headers({ location: oldRedirect }),
  });
  await verifyLive("rollback", checkout, {
    fetchImpl: fetch,
    rollbackRedirectSha256: oldRedirectHash,
  });
  await assert.rejects(
    verifyLive("rollback", checkout, {
      fetchImpl: fetch,
      rollbackRedirectSha256: digest("https://new.example/"),
    }),
    /Unexpected/,
  );
});

test("upload invokes pinned Wrangler with exact source, project, branch and SHA and fails closed", () => {
  const calls = [];
  const runner = (command, args, options) => {
    calls.push({ command, args, options });
    return { status: 0 };
  };
  upload(baseEnv, runner);
  assert.equal(
    calls[0].command,
    process.platform === "win32" ? "npx.cmd" : "npx",
  );
  assert.deepEqual(calls[0].args, [
    "--yes",
    "wrangler@4.173.1",
    "pages",
    "deploy",
    "shortlinks/public",
    "--project-name=jamula-links",
    "--branch=main",
    `--commit-hash=${sha}`,
  ]);
  assert.equal(calls[0].options.env.CLOUDFLARE_API_TOKEN, token);
  assert.equal(calls[0].options.env.CLOUDFLARE_ACCOUNT_ID, account);
  assert.throws(
    () => upload(baseEnv, () => ({ status: 1 })),
    /Wrangler upload failed \(1\)/,
  );
  assert.throws(
    () => upload(baseEnv, () => ({ status: null })),
    /no exit status/,
  );
  assert.throws(
    () => upload(baseEnv, () => ({ error: new Error("spawn failed") })),
    /spawn failed/,
  );
  assert.throws(
    () => upload({ ...baseEnv, CLOUDFLARE_ACCOUNT_ID: "" }, runner),
    /Missing Cloudflare account/,
  );
  assert.throws(
    () => upload({ ...baseEnv, CLOUDFLARE_API_TOKEN: "" }, runner),
    /Missing Cloudflare Pages token/,
  );
  assert.throws(
    () => upload({ ...baseEnv, GITHUB_REF: "refs/heads/topic" }, runner),
    /requires a deploy dispatch/,
  );
  assert.throws(
    () => upload({ ...baseEnv, GITHUB_SHA: "bad" }, runner),
    /Invalid dispatch SHA/,
  );
  assert.throws(
    () => upload({ ...baseEnv, CHANGE_TYPE: "rollback" }, runner),
    /requires a deploy dispatch/,
  );
});

test("workflow is manual-only and gates live verification on a successful upload", async () => {
  const workflow = await readFile(
    new URL("../workflows/shortlinks.yml", import.meta.url),
    "utf8",
  );
  assert.match(workflow, /on:\s+workflow_dispatch:/);
  assert.doesNotMatch(workflow, /^\s+(push|pull_request):/m);
  assert.match(
    workflow,
    /if: github\.ref == 'refs\/heads\/main' && github\.event_name == 'workflow_dispatch'/,
  );
  assert.match(workflow, /environment: shortlinks-deployment/);
  assert.match(workflow, /node \.github\/scripts\/shortlinks\.mjs gate/);
  assert.match(workflow, /node \.github\/scripts\/shortlinks\.mjs preflight/);
  assert.match(workflow, /node \.github\/scripts\/shortlinks\.mjs upload/);
  assert.match(
    workflow,
    /if: success\(\)\s+env:\s+CHANGE_TYPE: \$\{\{ inputs\.change_type \}\}\s+EXPECTED_ROLLBACK_REDIRECT_SHA256:/,
  );
  assert.match(workflow, /node \.github\/scripts\/shortlinks\.mjs verify/);
  assert.ok(
    workflow.indexOf("shortlinks.mjs preflight") <
      workflow.indexOf("shortlinks.mjs upload"),
  );
  assert.ok(
    workflow.indexOf("shortlinks.mjs upload") <
      workflow.indexOf("shortlinks.mjs verify"),
  );
});

test("monitor is scheduled and manually runnable from main without deployment credentials", async () => {
  const workflow = await readFile(
    new URL("../workflows/shortlinks-monitor.yml", import.meta.url),
    "utf8",
  );
  assert.match(workflow, /on:\s+schedule:\s+- cron: "[^"]+"\s+workflow_dispatch:/);
  assert.match(workflow, /if: github\.ref == 'refs\/heads\/main'/);
  assert.match(workflow, /permissions:\s+contents: read/);
  assert.match(workflow, /persist-credentials: false/);
  assert.deepEqual(
    [...workflow.matchAll(/^\s+run: (.+)$/gm)].map(([, command]) => command),
    ["node .github/scripts/shortlinks.mjs monitor"],
  );
  assert.doesNotMatch(workflow, /\b(?:environment|secrets|write|continue-on-error)\b/);
});

test("CLI routes verification and reports usage failures without contacting external services", async () => {
  const redirects = await readRedirects();
  const fetch = async (url) => {
    const pathname = new URL(url).pathname;
    return {
      status: 302,
      headers: new Headers({ location: redirects.get(pathname) }),
    };
  };
  await run(
    ["verify"],
    {
      CHANGE_TYPE: "rollback",
      EXPECTED_ROLLBACK_REDIRECT_SHA256: digest(redirects.get("/spellbook")),
    },
    fetch,
    async () => {},
  );
  const origins = new Set();
  await run(["monitor"], {}, async (url, options) => {
    const parsed = new URL(url);
    origins.add(parsed.hostname);
    assert.equal(options.redirect, "manual");
    assert.equal(options.headers, undefined);
    return healthyLiveResponse(parsed, redirects);
  });
  assert.deepEqual([...origins], HOSTS);
  const script = new URL("./shortlinks.mjs", import.meta.url);
  const result = spawnSync(process.execPath, [fileURLToPath(script)], {
    encoding: "utf8",
  });
  assert.equal(result.status, 1);
  assert.match(
    result.stderr,
    /Usage: shortlinks\.mjs gate\|preflight\|upload\|rollback\|verify\|monitor/,
  );
});
