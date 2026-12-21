import assert from "node:assert/strict";
import { test } from "node:test";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import childProcess, { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import {
  selectRelease,
  selectReleaseFromGitHub,
  ghApiJson,
  metadata,
  verifyMetadata,
  packageReleaseAsset,
  verifyRollbackAsset,
  verifyArtifactDigest,
  verifyRollbackMetadata,
  extractSelectionField,
  runReleaseCli,
} from "./release.mjs";
import {
  api,
  execute,
  verifyProductionSite,
  verifyLiveHostsMetadata,
  planDualSiteRecovery,
  PRODUCTION_URLS,
  CUSTOM_PRODUCTION_URLS,
} from "./production-deployment.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const sha = "a".repeat(40);
const oldSha = "b".repeat(40);
const tag = (version, revision = oldSha) => ({
  name: `v${version}`,
  commit: { sha: revision },
});
const release = (version) => ({
  tag_name: `v${version}`,
  draft: false,
  prerelease: false,
});

test("required PR validation builds and tests explicit release and versionless modes", () => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/required-pr-validation.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  assert.match(workflow, /^    name: required-pr-validation$/m);
  const steps = workflow.split("\n      - name: ");
  const names = [
    "Build static website",
    "Test generated website contracts",
    "Test website behavior regressions",
    "Build versionless preview website",
    "Test versionless preview contracts",
    "Test versionless preview behavior regressions",
  ];
  const commands = [
    "npm exec -- astro build",
    "node scripts/test_built_site.mjs",
    null,
  ];
  let previousIndex = -1;
  for (const [index, name] of names.entries()) {
    const matches = steps.filter((step) => step.startsWith(`${name}\n`));
    assert.equal(matches.length, 1, `${name} must run exactly once`);
    const step = matches[0];
    const stepIndex = steps.indexOf(step);
    assert.ok(
      stepIndex > previousIndex,
      `${name} must follow the previous mode step`,
    );
    previousIndex = stepIndex;
    assert.match(
      step,
      /^        if: steps\.changes\.outputs\.website == 'true'$/m,
    );
    assert.match(step, /^        env:$/m);
    if (index % 3 === 2) {
      assert.match(
        step,
        /^        run: >-\n          node --experimental-test-coverage --test\n          --test-coverage-include=public\/analytics-consent\.js\n          --test-coverage-lines=95 --test-coverage-branches=90\n          tests\/\*\.test\.mjs$/m,
      );
    } else {
      assert.ok(step.includes(`\n        run: ${commands[index % 3]}\n`));
    }
    const version = index < 3 ? "0.1.0" : "";
    assert.ok(
      step.includes(`\n          PUBLIC_RELEASE_VERSION: "${version}"\n`),
    );
    if (index < 3) {
      assert.doesNotMatch(step, /EXPECT_NO_RELEASE/);
    } else if (index > 3) {
      assert.match(step, /^          EXPECT_NO_RELEASE: "1"$/m);
    }
  }
});

test("first material release establishes baseline; fix requires history", () => {
  assert.equal(selectRelease([], [], "material", sha).version, "0.1.0");
  assert.throws(() => selectRelease([], [], "fix", sha), /No release exists/);
});

test("required PR validation preserves build contracts and measured behavior coverage", () => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/required-pr-validation.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  assert.match(workflow, /^    name: required-pr-validation$/m);
  const steps = workflow.split("\n      - name: ");
  const names = [
    "Build static website",
    "Test generated website contracts",
    "Test website behavior regressions",
  ];
  const commands = [
    "npm exec -- astro build",
    "node scripts/test_built_site.mjs",
    null,
  ];
  let previousIndex = -1;
  for (const [index, name] of names.entries()) {
    const matches = steps.filter((step) => step.startsWith(`${name}\n`));
    assert.equal(matches.length, 1, `${name} must run exactly once`);
    const step = matches[0];
    const stepIndex = steps.indexOf(step);
    assert.ok(
      stepIndex > previousIndex,
      `${name} must follow the previous mode step`,
    );
    previousIndex = stepIndex;
    assert.match(
      step,
      /^        if: steps\.changes\.outputs\.website == 'true'$/m,
    );
    if (index % 3 === 2) {
      assert.match(
        step,
        /^        run: >-\n          node --experimental-test-coverage --test\n          --test-coverage-include=public\/analytics-consent\.js\n          --test-coverage-lines=95 --test-coverage-branches=90\n          tests\/\*\.test\.mjs$/m,
      );
    } else {
      assert.ok(step.includes(`\n        run: ${commands[index % 3]}\n`));
    }
    assert.doesNotMatch(step, /EXPECT_NO_RELEASE/);
  }
});

test("increments highest release numerically, not API order", () => {
  const tags = [tag("0.2.9"), tag("0.10.2"), tag("0.1.0")];
  const releases = ["0.2.9", "0.10.2", "0.1.0"].map(release);
  assert.equal(
    selectRelease(tags, releases, "material", sha).version,
    "0.10.3",
  );
  assert.equal(selectRelease(tags, releases, "fix", sha).version, "0.10.2");
  assert.equal(selectRelease(tags, releases, "fix", sha).releaseSha, oldSha);
  assert.equal(selectRelease(tags, releases, "fix", oldSha).releaseSha, oldSha);
});

test("fails closed on ambiguous or malformed release history", () => {
  for (const [tags, releases] of [
    [[tag("0.1.0")], []],
    [[], [release("0.1.0")]],
    [[tag("0.1.0")], [{ ...release("0.1.0"), draft: true }]],
    [[tag("0.1.0")], [{ ...release("0.1.0"), prerelease: true }]],
    [[tag("01.1.0")], []],
    [[tag("0.0.9")], [release("0.0.9")]],
    [[tag("0.1.0"), tag("0.1.0")], [release("0.1.0")]],
    [[tag("0.1.0", sha)], [release("0.1.0")]],
    [[tag("0.1.0", "bad")], [release("0.1.0")]],
    [[tag("0.1.9007199254740991")], [release("0.1.9007199254740991")]],
  ]) {
    assert.throws(() => selectRelease(tags, releases, "material", sha));
  }
  assert.throws(() => selectRelease([], [], "other", sha));
  assert.throws(() => selectRelease([], [], "material", "bad"));
});

test("selection detects changed release history including moved tags", () => {
  const before = selectRelease([tag("0.1.0")], [release("0.1.0")], "fix", sha);
  const moved = selectRelease(
    [tag("0.1.0", sha)],
    [release("0.1.0")],
    "fix",
    sha,
  );
  assert.notEqual(before.fingerprint, moved.fingerprint);
});

test("deployment records associate release and actual SHA with both app statuses and finish helper", () => {
  for (const app of ["net", "com"])
    for (const change of ["material", "fix"]) {
      const calls = [];
      const env = {
        GITHUB_REPOSITORY: "test/repo",
        GITHUB_SERVER_URL: "https://github.com",
        DEPLOYMENT_SHA: sha,
        RELEASE_VERSION: "0.1.0",
        GITHUB_RUN_ID: "2",
        RELEASE_ATTEMPT: "1",
        CHANGE_TYPE: change,
        DEPLOYMENT_APP: app,
        GITHUB_OUTPUT: "out",
      };
      const request = (endpoint, body) => {
        calls.push({ endpoint, body });
        return "42";
      };
      let output = "";
      execute("start", [], env, request, (_, value) => {
        output += value;
      });
      execute(
        "finish",
        [],
        {
          ...env,
          DEPLOYMENT_ID: "42",
          VERIFY_OUTCOME: "success",
          DEPLOYED_URL: `https://${app}.example`,
        },
        request,
      );
      execute(
        "finish",
        [],
        {
          ...env,
          DEPLOYMENT_ID: "42",
          VERIFY_OUTCOME: "failure",
          DEPLOYED_URL: `https://${app}.example`,
        },
        request,
      );
      assert.equal(output, "id=42\n");
      assert.equal(calls[0].endpoint, "repos/test/repo/deployments");
      assert.equal(calls[0].body.ref, sha);
      assert.equal(calls[0].body.environment, `production-${app}`);
      assert.deepEqual(calls[0].body.payload, {
        release_tag: "v0.1.0",
        release_url: "https://github.com/test/repo/releases/tag/v0.1.0",
        deployed_sha: sha,
        run_id: "2",
        build_attempt: "1",
        change_type: change,
      });
      assert.deepEqual(
        calls.slice(1).map(({ body }) => body.state),
        ["in_progress", "success", "failure"],
      );
      assert.equal(calls[2].body.environment_url, `https://${app}.example`);
      assert.deepEqual(calls.slice(2), [
        {
          endpoint: "repos/test/repo/deployments/42/statuses",
          body: {
            state: "success",
            log_url: "https://github.com/test/repo/actions/runs/2",
            auto_inactive: false,
            environment_url: `https://${app}.example`,
          },
        },
        {
          endpoint: "repos/test/repo/deployments/42/statuses",
          body: {
            state: "failure",
            log_url: "https://github.com/test/repo/actions/runs/2",
            auto_inactive: false,
          },
        },
      ]);
    }
});

test("deployment record must exist before its in-progress status and output survives status failure", () => {
  const env = {
    GITHUB_REPOSITORY: "test/repo",
    GITHUB_SERVER_URL: "https://github.com",
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "1",
    RELEASE_ATTEMPT: "1",
    CHANGE_TYPE: "fix",
    DEPLOYMENT_APP: "net",
    GITHUB_OUTPUT: "out",
  };
  let output = "",
    count = 0;
  assert.throws(
    () =>
      execute(
        "start",
        [],
        env,
        () => {
          if (++count === 2) throw Error("status failed");
          return "42";
        },
        (_, value) => {
          output += value;
        },
      ),
    /status failed/,
  );
  assert.equal(output, "id=42\n");
  assert.throws(() => execute("status", ["42", "invalid", ""], env, () => {}));
});

test("deployment API sends JSON on stdin and returns the selected response value", () => {
  let invocation;
  const body = { ref: sha, production_environment: true };
  const result = api("repos/test/repo/deployments", body, ".id", (...args) => {
    invocation = args;
    return " 42\n";
  });
  assert.equal(result, "42");
  assert.deepEqual(invocation, [
    "gh",
    [
      "api",
      "--method",
      "POST",
      "repos/test/repo/deployments",
      "--input",
      "-",
      "--jq",
      ".id",
    ],
    {
      input: JSON.stringify(body),
      encoding: "utf8",
      stdio: ["pipe", "pipe", "inherit"],
    },
  ]);
});

test("deployment API omits the jq filter when no response projection is requested", () => {
  let command;
  assert.equal(
    api("repos/test/repo/deployments", { ref: sha }, undefined, (...args) => {
      command = args[1];
      return "created";
    }),
    "created",
  );
  assert.deepEqual(command, [
    "api",
    "--method",
    "POST",
    "repos/test/repo/deployments",
    "--input",
    "-",
  ]);
});

test("deployment record rejects invalid identity and status before any side effects", () => {
  const env = {
    GITHUB_REPOSITORY: "test/repo",
    GITHUB_SERVER_URL: "https://github.com",
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "2",
    RELEASE_ATTEMPT: "1",
    CHANGE_TYPE: "fix",
    DEPLOYMENT_APP: "net",
    GITHUB_OUTPUT: "out",
  };
  const invalid = [
    ["DEPLOYMENT_SHA", "A".repeat(40)],
    ["DEPLOYMENT_SHA", "a".repeat(39)],
    ["RELEASE_VERSION", "01.1.0"],
    ["RELEASE_VERSION", "1.0.0-rc.1"],
    ["GITHUB_RUN_ID", "0"],
    ["GITHUB_RUN_ID", "01"],
    ["RELEASE_ATTEMPT", "0"],
    ["RELEASE_ATTEMPT", "01"],
    ["CHANGE_TYPE", "other"],
    ["DEPLOYMENT_APP", "org"],
  ];
  let effects = 0;
  const effect = () => {
    effects++;
  };
  for (const [key, value] of invalid) {
    assert.throws(
      () => execute("start", [], { ...env, [key]: value }, effect, effect),
      /Invalid production deployment identity/,
      key,
    );
  }
  for (const args of [
    ["0", "success"],
    ["01", "failure"],
    ["42", "pending"],
    [],
  ]) {
    assert.throws(
      () => execute("status", args, env, effect, effect),
      /Invalid deployment status/,
    );
  }
  assert.throws(
    () => execute("unknown", [], env, effect, effect),
    /Unknown deployment command/,
  );
  assert.equal(effects, 0);
});

test("deployment record stops on create, invalid ID, and output failures", () => {
  const env = {
    GITHUB_REPOSITORY: "test/repo",
    GITHUB_SERVER_URL: "https://github.com",
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "2",
    RELEASE_ATTEMPT: "1",
    CHANGE_TYPE: "material",
    DEPLOYMENT_APP: "com",
    GITHUB_OUTPUT: "out",
  };
  for (const [scenario, result, expected] of [
    ["create failure", new Error("create failed"), ["request"]],
    ["invalid ID", "0", ["request"]],
    ["output failure", "42", ["request", "append"]],
  ]) {
    const events = [];
    assert.throws(
      () =>
        execute(
          "start",
          [],
          env,
          () => {
            events.push("request");
            if (result instanceof Error) throw result;
            return result;
          },
          () => {
            events.push("append");
            throw new Error("output failed");
          },
        ),
      scenario === "invalid ID" ? /Invalid deployment ID/ : /failed/,
      scenario,
    );
    assert.deepEqual(events, expected, scenario);
  }
});

test("deployment record GitHub adapter posts JSON and propagates command failures", (t) => {
  const calls = [];
  const output = [];
  t.mock.method(childProcess, "execFileSync", (command, args, options) => {
    calls.push({ command, args, options });
    if (calls.length === 3) throw new Error("gh failed");
    return calls.length === 1 ? " 42\n" : "\n";
  });
  const env = {
    GITHUB_REPOSITORY: "test/repo",
    GITHUB_SERVER_URL: "https://github.com",
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "2",
    RELEASE_ATTEMPT: "1",
    CHANGE_TYPE: "fix",
    DEPLOYMENT_APP: "net",
    GITHUB_OUTPUT: "out",
  };
  execute("start", [], env, undefined, (file, value) =>
    output.push([file, value]),
  );
  assert.throws(() => execute("status", ["42", "failure"], env), /gh failed/);
  assert.deepEqual(output, [["out", "id=42\n"]]);
  assert.equal(calls.length, 3);
  assert.equal(calls[0].command, "gh");
  assert.deepEqual(calls[0].args, [
    "api",
    "--method",
    "POST",
    "repos/test/repo/deployments",
    "--input",
    "-",
    "--jq",
    ".id",
  ]);
  assert.deepEqual(JSON.parse(calls[0].options.input), {
    ref: sha,
    auto_merge: false,
    required_contexts: [],
    environment: "production-net",
    production_environment: true,
    description: "Jamula net deployment for v0.1.0",
    payload: {
      release_tag: "v0.1.0",
      release_url: "https://github.com/test/repo/releases/tag/v0.1.0",
      deployed_sha: sha,
      run_id: "2",
      build_attempt: "1",
      change_type: "fix",
    },
  });
  assert.deepEqual(calls[1].args, [
    "api",
    "--method",
    "POST",
    "repos/test/repo/deployments/42/statuses",
    "--input",
    "-",
  ]);
  assert.deepEqual(JSON.parse(calls[1].options.input), {
    state: "in_progress",
    log_url: "https://github.com/test/repo/actions/runs/2",
    auto_inactive: false,
  });
  assert.equal(calls[1].options.encoding, "utf8");
  assert.deepEqual(calls[1].options.stdio, ["pipe", "pipe", "inherit"]);
});

test("deployment record CLI rejects unknown commands and verify errors without contacting GitHub", () => {
  const unknown = spawnSync(
    process.execPath,
    [path.join(__dirname, "production-deployment.mjs"), "unknown"],
    { encoding: "utf8" },
  );
  assert.ifError(unknown.error);
  assert.equal(unknown.status, 1);
  assert.match(unknown.stderr, /Unknown deployment command/);

  const badVerify = spawnSync(
    process.execPath,
    [path.join(__dirname, "production-deployment.mjs"), "verify"],
    {
      encoding: "utf8",
      env: {
        ...process.env,
        DEPLOYMENT_APP: "net",
        DEPLOYED_URL: "https://evil.example",
      },
    },
  );
  assert.ifError(badVerify.error);
  assert.equal(badVerify.status, 1);
  assert.match(badVerify.stderr, /unexpected URL/);

  const badVerifyHosts = spawnSync(
    process.execPath,
    [path.join(__dirname, "production-deployment.mjs"), "verify-hosts"],
    {
      encoding: "utf8",
      env: {
        ...process.env,
        RELEASE_VERSION: "bad",
      },
    },
  );
  assert.ifError(badVerifyHosts.error);
  assert.equal(badVerifyHosts.status, 1);
  assert.match(badVerifyHosts.stderr, /Invalid release version/);
});

test("verifyProductionSite enforces readiness, release metadata, headers, robots, and 404 contracts", async (t) => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "prod-verify-"));
  t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
  const configSource = path.join(
    __dirname,
    "../../www/public/staticwebapp.config.json",
  );
  const configPath = path.join(directory, "staticwebapp.config.json");
  const config = JSON.parse(fs.readFileSync(configSource, "utf8"));
  fs.writeFileSync(configPath, JSON.stringify(config));

  const validHeaders = Object.fromEntries(
    Object.entries(config.globalHeaders).map(([k, v]) => [k.toLowerCase(), v]),
  );
  validHeaders["strict-transport-security"] = "max-age=31536000";

  for (const app of ["net", "com"]) {
    const url = PRODUCTION_URLS[app];
    const summaryPath = path.join(directory, `${app}-summary.md`);
    const env = {
      DEPLOYMENT_APP: app,
      DEPLOYED_URL: `${url}/`,
      RELEASE_VERSION: "0.1.0",
      DEPLOYMENT_SHA: sha,
      GITHUB_RUN_ID: "7",
      RELEASE_ATTEMPT: "2",
      ARTIFACT_DIGEST: "sha256:abc",
      GITHUB_STEP_SUMMARY: summaryPath,
    };
    const delays = [];
    let homeCalls = 0;
    let metaCalls = 0;
    await verifyProductionSite(env, {
      configPath,
      sleep: async (ms) => delays.push(ms),
      request: async (target) => {
        if (target === `${url}/`) {
          homeCalls += 1;
          if (homeCalls === 1) throw new Error("warming up");
          return {
            status: 200,
            headers: validHeaders,
            body: Buffer.from("<title>Jamula</title>"),
          };
        }
        if (target === `${url}/release.json?run=7-2`) {
          metaCalls += 1;
          if (metaCalls === 1) {
            return {
              status: 200,
              headers: {},
              body: Buffer.from(
                JSON.stringify({
                  version: "0.0.9",
                  revision: sha,
                  run: "7",
                  attempt: "2",
                }),
              ),
            };
          }
          return {
            status: 200,
            headers: {},
            body: Buffer.from(
              JSON.stringify({
                version: "0.1.0",
                revision: sha,
                run: "7",
                attempt: "2",
              }),
            ),
          };
        }
        if (target === `${url}/robots.txt`) {
          return {
            status: 200,
            headers: { "content-type": "text/plain; charset=utf-8" },
            body: Buffer.alloc(0),
          };
        }
        assert.equal(target, `${url}/__jamula_missing_route__`);
        return {
          status: 404,
          headers: {},
          body: Buffer.from("Page not found"),
        };
      },
    });
    assert.deepEqual(delays, [10000, 10000]);
    const summary = fs.readFileSync(summaryPath, "utf8");
    assert.match(summary, /Verified Azure deployment/);
    assert.ok(summary.includes(sha));
  }

  const baseEnv = {
    DEPLOYMENT_APP: "net",
    DEPLOYED_URL: PRODUCTION_URLS.net,
    RELEASE_VERSION: "0.1.0",
    DEPLOYMENT_SHA: sha,
    GITHUB_RUN_ID: "7",
    RELEASE_ATTEMPT: "2",
    ARTIFACT_DIGEST: "sha256:abc",
    GITHUB_STEP_SUMMARY: path.join(directory, "fail-summary.md"),
  };

  await assert.rejects(
    verifyProductionSite({ ...baseEnv, DEPLOYMENT_APP: "bad" }, { configPath }),
    /Invalid production deployment app/,
  );
  await assert.rejects(
    verifyProductionSite(
      { ...baseEnv, DEPLOYED_URL: PRODUCTION_URLS.com },
      { configPath },
    ),
    /unexpected URL/,
  );
  await assert.rejects(
    verifyProductionSite(baseEnv, {
      configPath,
      sleep: async () => {},
      request: async () => ({
        status: 503,
        headers: {},
        body: Buffer.alloc(0),
      }),
    }),
    /home page did not become ready/,
  );
  await assert.rejects(
    verifyProductionSite(baseEnv, {
      configPath,
      sleep: async () => {},
      request: async (target) =>
        target.includes("release.json")
          ? { status: 404, headers: {}, body: Buffer.alloc(0) }
          : {
              status: 200,
              headers: validHeaders,
              body: Buffer.from("<title>Jamula</title>"),
            },
    }),
    /Live release metadata did not match/,
  );

  const okMeta = Buffer.from(
    JSON.stringify({ version: "0.1.0", revision: sha, run: "7", attempt: "2" }),
  );
  for (const [override, expected] of [
    [
      (target, callCount) =>
        target.endsWith("/") && callCount > 1
          ? { status: 500, headers: validHeaders, body: Buffer.alloc(0) }
          : null,
      /home page did not return 200/,
    ],
    [
      (target, callCount) =>
        target.endsWith("/") && callCount > 1
          ? {
              status: 200,
              headers: validHeaders,
              body: Buffer.from("<title>Wrong</title>"),
            }
          : null,
      /unexpected title/,
    ],
    [
      (target) =>
        target.endsWith("/robots.txt")
          ? { status: 404, headers: {}, body: Buffer.alloc(0) }
          : null,
      /robots\.txt did not return 200/,
    ],
    [
      (target) =>
        target.endsWith("/robots.txt")
          ? {
              status: 200,
              headers: { "content-type": "text/html" },
              body: Buffer.alloc(0),
            }
          : null,
      /Unexpected robots\.txt Content-Type/,
    ],
    [
      (target) =>
        target.endsWith("/__jamula_missing_route__")
          ? { status: 200, headers: {}, body: Buffer.from("Page not found") }
          : null,
      /missing route did not return 404/,
    ],
    [
      (target) =>
        target.endsWith("/__jamula_missing_route__")
          ? { status: 404, headers: {}, body: Buffer.from("Generic error") }
          : null,
      /expected 404 page/,
    ],
  ]) {
    let calls = 0;
    await assert.rejects(
      verifyProductionSite(baseEnv, {
        configPath,
        sleep: async () => {},
        request: async (target) => {
          calls += 1;
          const custom = override(target, calls);
          if (custom) return custom;
          if (target.includes("release.json")) {
            return { status: 200, headers: {}, body: okMeta };
          }
          if (target.endsWith("/robots.txt")) {
            return {
              status: 200,
              headers: { "content-type": "text/plain" },
              body: Buffer.alloc(0),
            };
          }
          if (target.endsWith("/__jamula_missing_route__")) {
            return {
              status: 404,
              headers: {},
              body: Buffer.from("Page not found"),
            };
          }
          return {
            status: 200,
            headers: validHeaders,
            body: Buffer.from("<title>Jamula</title>"),
          };
        },
      }),
      expected,
    );
  }
});

test("verifyProductionSite stops at the readiness retry limit without writing a success summary", async (t) => {
  const origin = PRODUCTION_URLS.net;
  const env = {
    DEPLOYMENT_APP: "net",
    DEPLOYED_URL: origin,
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "7",
    RELEASE_ATTEMPT: "2",
    GITHUB_STEP_SUMMARY: "unused-summary.md",
  };
  const homeUrl = `${origin}/`;
  const releaseUrl = `${origin}/release.json?run=7-2`;
  const stale = Buffer.from(
    JSON.stringify({
      version: "0.1.0",
      revision: oldSha,
      run: "7",
      attempt: "2",
    }),
  );
  const noCache = { "Cache-Control": "no-cache" };

  for (const { name, probe, before, error } of [
    {
      name: "home never becomes ready",
      probe: [homeUrl, 200, undefined],
      before: [],
      error: /deployed home page did not become ready/,
    },
    {
      name: "release metadata never becomes current",
      probe: [releaseUrl, 200, noCache],
      before: [[homeUrl, 200, undefined]],
      error: /Live release metadata did not match the deployed artifact/,
    },
  ]) {
    await t.test(name, async () => {
      const events = [];
      const summaries = [];
      await assert.rejects(
        verifyProductionSite(env, {
          request: async (url, status, headers) => {
            events.push([url, status, headers]);
            return {
              status: url === homeUrl && before.length === 0 ? 503 : 200,
              body: stale,
              headers: {},
            };
          },
          sleep: async (ms) => events.push(ms),
          append: (...args) => summaries.push(args),
        }),
        error,
      );
      assert.deepEqual(events, [
        ...before,
        ...Array.from({ length: 17 }, () => [probe, 10000]).flat(),
        probe,
      ]);
      assert.deepEqual(summaries, []);
    });
  }
});

test("verifyProductionSite accepts fresh metadata on the final attempt before checking the deployed pages", async () => {
  const origin = PRODUCTION_URLS.com;
  const env = {
    DEPLOYMENT_APP: "com",
    DEPLOYED_URL: origin,
    DEPLOYMENT_SHA: sha,
    ARTIFACT_SHA: oldSha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "7",
    ARTIFACT_RUN_ID: "5",
    RELEASE_ATTEMPT: "2",
    ARTIFACT_DIGEST: "sha256:fixture",
    GITHUB_STEP_SUMMARY: "release-summary.md",
  };
  const configPath = path.join(
    __dirname,
    "../../www/public/staticwebapp.config.json",
  );
  const config = JSON.parse(fs.readFileSync(configPath, "utf8"));
  const homeHeaders = Object.fromEntries(
    Object.entries(config.globalHeaders).map(([name, value]) => [
      name.toLowerCase(),
      value,
    ]),
  );
  homeHeaders["strict-transport-security"] = "max-age=31536000";
  const homeUrl = `${origin}/`;
  const releaseUrl = `${origin}/release.json?run=7-2`;
  const robotsUrl = `${origin}/robots.txt`;
  const missingUrl = `${origin}/__jamula_missing_route__`;
  const noCache = { "Cache-Control": "no-cache" };
  const events = [];
  let releaseAttempts = 0;
  const summaries = [];
  await verifyProductionSite(env, {
    configPath,
    request: async (url, status, headers) => {
      events.push([url, status, headers]);
      switch (url) {
        case homeUrl:
          return {
            status: 200,
            headers: homeHeaders,
            body: Buffer.from("<title>Jamula</title>"),
          };
        case releaseUrl:
          releaseAttempts += 1;
          return {
            status: 200,
            body: Buffer.from(
              JSON.stringify({
                version: "0.1.0",
                revision: oldSha,
                run: releaseAttempts === 18 ? "5" : "7",
                attempt: "2",
              }),
            ),
          };
        case robotsUrl:
          return { status: 200, headers: { "content-type": "text/plain" } };
        case missingUrl:
          return { status: 404, body: Buffer.from("Page not found") };
        default:
          throw new Error(`Unexpected verification URL: ${url}`);
      }
    },
    sleep: async (ms) => events.push(ms),
    append: (...args) => {
      events.push("publish verification summary");
      summaries.push(args);
    },
  });

  const metadataProbe = [releaseUrl, 200, noCache];
  assert.deepEqual(events, [
    [homeUrl, 200, undefined],
    ...Array.from({ length: 17 }, () => [metadataProbe, 10000]).flat(),
    metadataProbe,
    [homeUrl, 200, noCache],
    [robotsUrl, 200, undefined],
    [missingUrl, 404, undefined],
    "publish verification summary",
  ]);
  assert.equal(summaries[0][0], "release-summary.md");
  assert.ok(summaries[0][1].includes(`- Revision: \`${oldSha}\``));
});

test("verifyLiveHostsMetadata blocks publication when the last default host stays stale", async () => {
  const env = {
    DEPLOYMENT_SHA: sha,
    RELEASE_VERSION: "0.1.0",
    GITHUB_RUN_ID: "7",
    RELEASE_ATTEMPT: "2",
  };
  const staleHost = "https://www.jamula.com";
  const suffix = "/release.json?run=7-2";
  const events = [];
  await assert.rejects(
    verifyLiveHostsMetadata(env, {
      request: async (url, status, headers) => {
        events.push([url, status, headers]);
        return {
          status: 200,
          body: Buffer.from(
            JSON.stringify({
              version: "0.1.0",
              revision: sha,
              run: "7",
              attempt: url === `${staleHost}${suffix}` ? "1" : "2",
            }),
          ),
        };
      },
      sleep: async (ms) => events.push(ms),
    }),
    /Live host https:\/\/www\.jamula\.com did not serve the expected release metadata/,
  );

  const probe = (host) => [
    `${host}${suffix}`,
    200,
    { "Cache-Control": "no-cache" },
  ];
  assert.deepEqual(events, [
    ...[
      PRODUCTION_URLS.net,
      PRODUCTION_URLS.com,
      "https://jamula.net",
      "https://www.jamula.net",
      "https://jamula.com",
    ].map(probe),
    ...Array.from({ length: 17 }, () => [probe(staleHost), 10000]).flat(),
    probe(staleHost),
  ]);
});

test("live metadata must match version, revision and build run attempt", () => {
  const expected = metadata("0.1.0", sha, "123", "2");
  verifyMetadata(JSON.parse(JSON.stringify(expected)), expected);
  for (const [key, value] of Object.entries({
    version: "0.1.1",
    revision: oldSha,
    run: "124",
    attempt: "1",
  })) {
    assert.throws(() =>
      verifyMetadata({ ...expected, [key]: value }, expected),
    );
  }
  assert.throws(() => metadata("v0.1.0", sha, "123", "2"));
  assert.throws(() => metadata("0.1.0", sha, "0", "2"));
  assert.throws(() => verifyMetadata(null, expected));
});

test("release CLI selects history from paginated JSON files and optionally writes GITHUB_OUTPUT", () => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "release-cli-"));
  try {
    const tagsFile = path.join(directory, "tags.json");
    const releasesFile = path.join(directory, "releases.json");
    const outputFile = path.join(directory, "github-output.txt");
    fs.writeFileSync(tagsFile, JSON.stringify([[tag("0.1.0")]]));
    fs.writeFileSync(releasesFile, JSON.stringify([[release("0.1.0")]]));
    const result = spawnSync(
      process.execPath,
      [
        path.join(__dirname, "release.mjs"),
        "select",
        tagsFile,
        releasesFile,
        "material",
        sha,
      ],
      { encoding: "utf8" },
    );
    assert.equal(result.status, 0, result.stderr);
    const selection = JSON.parse(result.stdout);
    assert.equal(selection.version, "0.1.1");
    assert.equal(selection.releaseSha, oldSha);

    const logs = [];
    runReleaseCli(
      ["select", tagsFile, releasesFile, "material", sha, outputFile],
      fs.appendFileSync,
      (line) => logs.push(line),
    );
    assert.equal(logs.length, 1);
    const outputText = fs.readFileSync(outputFile, "utf8");
    assert.match(outputText, /^version=0\.1\.1\nselection=\{.*\}\n$/);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
});

test("release CLI writes and verifies exact deployment metadata", () => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "release-cli-"));
  const metadataFile = path.join(directory, "release.json");
  try {
    const command = (name) =>
      spawnSync(
        process.execPath,
        [
          path.join(__dirname, "release.mjs"),
          name,
          metadataFile,
          "0.1.0",
          sha,
          "123",
          "2",
        ],
        { encoding: "utf8" },
      );
    const written = command("write");
    assert.equal(written.status, 0, written.stderr);
    assert.deepEqual(JSON.parse(fs.readFileSync(metadataFile, "utf8")), {
      version: "0.1.0",
      revision: sha,
      run: "123",
      attempt: "2",
    });
    const verified = command("verify");
    assert.equal(verified.status, 0, verified.stderr);
    fs.writeFileSync(metadataFile, JSON.stringify({ version: "0.1.1" }));
    const stale = command("verify");
    assert.equal(stale.status, 1);
    assert.match(stale.stderr, /does not match this deployment/);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
});

test("release CLI rejects unknown commands and malformed history JSON", () => {
  const unknown = spawnSync(
    process.execPath,
    [path.join(__dirname, "release.mjs"), "unknown"],
    { encoding: "utf8" },
  );
  assert.equal(unknown.status, 1);
  assert.match(unknown.stderr, /Unknown release command/);

  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "release-cli-"));
  try {
    const invalidFile = path.join(directory, "invalid.json");
    fs.writeFileSync(invalidFile, "{");
    const malformed = spawnSync(
      process.execPath,
      [
        path.join(__dirname, "release.mjs"),
        "select",
        invalidFile,
        invalidFile,
        "material",
        sha,
      ],
      { encoding: "utf8" },
    );
    assert.equal(malformed.status, 1);
    assert.match(malformed.stderr, /JSON|Unexpected end/);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
});

test("release wiring preserves isolation, serialization and publication ordering", () => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/azure-static-web-apps.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  const prepare = workflow.split("\n  prepare:")[1].split("\n  build:")[0];
  const attest = workflow.split("\n  attest:")[1].split("\n  deploy:")[0];
  const publish = workflow.split("\n  publish:")[1];
  assert.doesNotMatch(workflow, /^  push:/m);
  assert.match(workflow, /cancel-in-progress:.*pull_request/);
  assert.match(workflow, /\|\| 'production'/);
  assert.match(prepare, /Non-main or stale release revision[\s\S]*exit 1/);
  assert.match(
    prepare,
    /node \.github\/scripts\/release\.mjs select-live "\$GITHUB_OUTPUT"/,
  );
  assert.match(workflow, /name: swa-site-\$\{\{ env\.DEPLOYMENT_SHA \}\}/);
  assert.match(attest, /needs: \[prepare, build\]/);
  assert.match(attest, /github\.event_name == 'workflow_dispatch'/);
  assert.match(attest, /github\.ref == 'refs\/heads\/main'/);
  assert.match(attest, /id-token: write/);
  assert.match(attest, /attestations: write/);
  assert.match(attest, /uses: actions\/attest-build-provenance@/);
  assert.match(
    attest,
    /subject-digest: sha256:\$\{\{ needs\.build\.outputs\.artifact_digest \}\}/,
  );
  assert.doesNotMatch(attest, /secrets\.|environment:/);
  assert.match(publish, /needs: \[prepare, build, deploy, deploy-com\]/);
  assert.match(publish, /contents: write/);
  assert.match(
    publish,
    /name: swa-release-assets-\$\{\{ env\.DEPLOYMENT_SHA \}\}-\$\{\{ github\.run_id \}\}-\$\{\{ needs\.build\.outputs\.release_attempt \}\}/,
  );
  assert.match(publish, /node \.github\/scripts\/release\.mjs select-live/);
  assert.match(
    workflow.split("\n  publish:")[0],
    /permissions:\n  contents: read/,
  );
  assert.ok(
    publish.includes(
      "node .github/scripts/production-deployment.mjs verify-hosts",
    ),
  );
  assert.ok(
    publish.indexOf(
      "node .github/scripts/production-deployment.mjs verify-hosts",
    ) < publish.indexOf("gh api --method POST"),
  );
  assert.ok(
    publish.indexOf("gh api --method POST") <
      publish.indexOf("gh release create"),
  );
  for (const name of ["deploy", "deploy-com"]) {
    const body = workflow.split(`\n  ${name}:`)[1].split(/\n  [\w-]+:/)[0];
    assert.match(body, /needs: \[prepare, build, attest\]/);
    assert.match(body, /github\.event_name == 'workflow_dispatch'/);
    assert.match(body, /github\.ref == 'refs\/heads\/main'/);
    assert.match(body, /environment: swa-deployment/);
    assert.ok(
      body.indexOf("Require current main revision") <
        body.indexOf("Record production deployment"),
    );
    assert.ok(
      body.indexOf("Record production deployment") <
        body.indexOf("Deploy prebuilt site"),
    );
    assert.ok(
      body.indexOf("Deploy prebuilt site") <
        body.indexOf("production-deployment.mjs verify"),
    );
    assert.match(body, /deployments: write/);
    assert.match(body, /if: always\(\) && steps\.record\.outputs\.id != ''/);
    assert.match(body, /steps\.verify\.outcome/);
  }
});

test("publication fails before writing on stale identity, main or history", () => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/azure-static-web-apps.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  const publish = workflow.split("\n  publish:")[1];
  const script = publish
    .match(/        run: \|\n([\s\S]*)/)[1]
    .replace(/^          /gm, "");
  for (const [scenario, overrides, expected] of [
    ["success", {}, [true, true]],
    ["fix reuse", { CHANGE_TYPE: "fix", TEST_EXISTING: "1" }, [false, false]],
    [
      "rollback exact artifact",
      {
        CHANGE_TYPE: "rollback",
        ROLLBACK_TAG: "v0.1.0",
        ARTIFACT_SHA: oldSha,
        ARTIFACT_RUN_ID: "42",
        TEST_EXISTING: "1",
        TEST_WITH_ASSETS: "1",
      },
      [false, false],
    ],
    [
      "rollback actions artifact",
      {
        CHANGE_TYPE: "rollback",
        ROLLBACK_TAG: "v0.1.0",
        ROLLBACK_RUN_ID: "47732869212",
        ARTIFACT_SHA: oldSha,
        ARTIFACT_RUN_ID: "47732869212",
        TEST_EXISTING: "1",
      },
      [false, false],
    ],
    [
      "fix moved tag",
      { CHANGE_TYPE: "fix", TEST_EXISTING: "1", TEST_MOVED: "1" },
      [false, false],
    ],
    ["stale site", { TEST_VERSION: "0.0.9" }, [false, false]],
    ["stale main", { TEST_MAIN: oldSha }, [false, false]],
    ["changed history", { TEST_HISTORY: "1" }, [false, false]],
    ["release creation failure", { TEST_FAILURE: "1" }, [true, false]],
    [
      "main advanced after release creation",
      { TEST_MAIN_AFTER_RELEASE: "1" },
      [true, true],
    ],
  ]) {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "release-test-"));
    try {
      fs.mkdirSync(path.join(directory, ".github/scripts"), {
        recursive: true,
      });
      for (const scriptFile of [
        "release.mjs",
        "production-deployment.mjs",
        "verify-preview.mjs",
        "verify-swa-csp.mjs",
      ]) {
        fs.copyFileSync(
          path.join(__dirname, scriptFile),
          path.join(directory, ".github/scripts", scriptFile),
        );
      }
      if ((overrides.CHANGE_TYPE || "material") === "material") {
        const distDir = path.join(directory, "sample-dist");
        fs.mkdirSync(distDir, { recursive: true });
        fs.writeFileSync(path.join(distDir, "index.html"), "<title>J</title>");
        fs.writeFileSync(path.join(distDir, "404.html"), "Page not found");
        fs.writeFileSync(path.join(distDir, "robots.txt"), "User-agent: *\n");
        fs.writeFileSync(
          path.join(distDir, "staticwebapp.config.json"),
          "{}\n",
        );
        fs.writeFileSync(
          path.join(distDir, "release.json"),
          JSON.stringify({
            version: "0.1.0",
            revision: sha,
            run: "1",
            attempt: "1",
          }),
        );
        packageReleaseAsset(
          distDir,
          path.join(directory, "release-assets"),
          "0.1.0",
          sha,
        );
      }
      const existingAssets = overrides.TEST_WITH_ASSETS
        ? [
            {
              id: 10,
              name: `swa-site-v0.1.0-${oldSha}.zip`,
              state: "uploaded",
            },
            {
              id: 11,
              name: `swa-site-v0.1.0-${oldSha}.zip.sha256`,
              state: "uploaded",
            },
          ]
        : [];
      const rollbackRun = overrides.ROLLBACK_RUN_ID
        ? {
            id: Number(overrides.ROLLBACK_RUN_ID),
            event: "workflow_dispatch",
            head_branch: "main",
            conclusion: "success",
            head_sha: oldSha,
          }
        : null;
      const runArtifacts = overrides.ROLLBACK_RUN_ID
        ? [
            {
              id: 901,
              name: `swa-site-${oldSha}`,
              expired: false,
              size_in_bytes: 1024,
              digest: `sha256:${"e".repeat(64)}`,
              workflow_run: {
                id: Number(overrides.ROLLBACK_RUN_ID),
                head_sha: oldSha,
              },
            },
          ]
        : [];
      const probedUrls = path.join(directory, "probed-urls.txt");
      const shell = `
        node() {
          if [[ "$1" == ".github/scripts/production-deployment.mjs" && "$2" == "verify-hosts" ]]; then
            command node --input-type=module -e '
              import fs from "node:fs";
              import { verifyLiveHostsMetadata } from "./.github/scripts/production-deployment.mjs";
              await verifyLiveHostsMetadata(process.env, {
                sleep: async () => {},
                request: async (url) => {
                  fs.appendFileSync("probed-urls.txt", \`\${url}\\n\`);
                  return {
                    status: 200,
                    headers: {},
                    body: Buffer.from(
                      JSON.stringify({
                        version: process.env.TEST_VERSION || "0.1.0",
                        revision: process.env.ARTIFACT_SHA || process.env.DEPLOYMENT_SHA,
                        run: process.env.ARTIFACT_RUN_ID || "1",
                        attempt: "1",
                      }),
                    ),
                  };
                },
              });
            ' -- eval.mjs
            return $?
          fi
          if [[ "$1" == ".github/scripts/release.mjs" && "$2" == "select-live" ]]; then
            command node --input-type=module -e '
              import { runReleaseCli } from "./.github/scripts/release.mjs";
              const hasExisting = Boolean(process.env.TEST_HISTORY || process.env.TEST_EXISTING);
              runReleaseCli(
                ["select-live"],
                undefined,
                console.log,
                process.env,
                (ghArgs) => {
                  const joined = ghArgs.join(" ");
                  if (joined.includes("/tags?")) {
                    return hasExisting
                      ? [[{ name: "v0.1.0", commit: { sha: process.env.TEST_MAIN_HISTORY } }]]
                      : [[]];
                  }
                  if (joined.includes("/releases?")) {
                    return hasExisting
                      ? [[{ tag_name: "v0.1.0", draft: false, prerelease: false, assets: JSON.parse(process.env.TEST_EXISTING_ASSETS) }]]
                      : [[]];
                  }
                  if (joined.includes("/artifacts?")) {
                    return JSON.parse(process.env.TEST_RUN_ARTIFACTS);
                  }
                  return JSON.parse(process.env.TEST_ROLLBACK_RUN);
                },
              );
            ' -- eval.mjs
            return $?
          fi
          command node "$@"
        }
        gh() {
          case "$*" in
            *git/ref/heads/main*)
              if [[ -n "\${TEST_MAIN_AFTER_RELEASE:-}" && -f release-created ]]; then
                printf '%s\\n' "$TEST_MAIN_HISTORY"
              else
                printf '%s\\n' "\${TEST_MAIN:-$DEPLOYMENT_SHA}"
              fi ;;
            *tags?per_page=100*)
              if [[ -n "\${TEST_HISTORY:-}\${TEST_EXISTING:-}" ]]; then printf '[[{"name":"v0.1.0","commit":{"sha":"%s"}}]]' "$TEST_MAIN_HISTORY"; else printf '[[]]'; fi ;;
            *releases?per_page=100*)
              if [[ -n "\${TEST_HISTORY:-}\${TEST_EXISTING:-}" ]]; then printf '[[{"tag_name":"v0.1.0","draft":false,"prerelease":false,"assets":%s}]]' "$TEST_EXISTING_ASSETS"; else printf '[[]]'; fi ;;
            *actions/runs/*/artifacts*)
              printf '%s' "$TEST_RUN_ARTIFACTS" ;;
            *actions/runs/*)
              printf '%s' "$TEST_ROLLBACK_RUN" ;;
            *git/refs*) : > tag-created ;;
            release\\ create*)
              [[ "$*" != *".release-assets/"* ]] || return 96
              [[ "$*" == *"release-assets/swa-site-v0.1.0-$DEPLOYMENT_SHA.zip"* ]] || return 98
              [[ "$*" == *"release-assets/swa-site-v0.1.0-$DEPLOYMENT_SHA.zip.sha256"* ]] || return 97
              [[ -z "\${TEST_FAILURE:-}" ]] || return 1
              : > release-created ;;
            release\\ upload*)
              return 95 ;;
            *) return 99 ;;
          esac
        }
        ${script}
      `;
      const result = spawnSync("bash", ["-c", shell], {
        cwd: directory,
        encoding: "utf8",
        env: {
          ...process.env,
          ...overrides,
          DEPLOYMENT_SHA: sha,
          TEST_MAIN_HISTORY: overrides.TEST_MOVED ? sha : oldSha,
          TEST_EXISTING_ASSETS: JSON.stringify(existingAssets),
          TEST_ROLLBACK_RUN: JSON.stringify(rollbackRun),
          TEST_RUN_ARTIFACTS: JSON.stringify([{ artifacts: runArtifacts }]),
          RELEASE_VERSION: "0.1.0",
          RELEASE_ATTEMPT: "1",
          GITHUB_RUN_ID: "1",
          GITHUB_REPOSITORY: "test/repo",
          GITHUB_STEP_SUMMARY: "summary.txt",
          NET_URL: "https://net.example",
          COM_URL: "https://com.example",
          CHANGE_TYPE: overrides.CHANGE_TYPE || "material",
          RELEASE_SELECTION: JSON.stringify(
            selectRelease(
              overrides.TEST_EXISTING ? [tag("0.1.0")] : [],
              overrides.TEST_EXISTING
                ? [{ ...release("0.1.0"), assets: existingAssets }]
                : [],
              overrides.CHANGE_TYPE || "material",
              sha,
              {
                rollbackTag: overrides.ROLLBACK_TAG || "",
                rollbackSha: overrides.ROLLBACK_SHA || "",
                rollbackRunId: overrides.ROLLBACK_RUN_ID || "",
                rollbackRun,
                runArtifacts,
              },
            ),
          ),
        },
      });
      assert.ifError(result.error);
      assert.equal(
        result.status === 0,
        [
          "success",
          "fix reuse",
          "rollback exact artifact",
          "rollback actions artifact",
        ].includes(scenario),
        result.stderr,
      );
      if (result.status === 0) {
        const urls = fs
          .readFileSync(probedUrls, "utf8")
          .trim()
          .split("\n")
          .map((entry) => entry.split("/release.json")[0]);
        assert.deepEqual(urls, [
          "https://net.example",
          "https://com.example",
          ...CUSTOM_PRODUCTION_URLS,
        ]);
      }
      assert.deepEqual(
        ["tag-created", "release-created"].map((file) =>
          fs.existsSync(path.join(directory, file)),
        ),
        expected,
        scenario,
      );
    } finally {
      fs.rmSync(directory, { recursive: true, force: true });
    }
  }
});

test("dual-site recovery rehearsal covers partial failures, first-release recovery, interrupted publish, orphan tags, and rollback", () => {
  // Converged first release
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "success",
    }),
    {
      status: "converged",
      releasePublished: true,
      failedApps: [],
      recoveryAction: "none",
      changeType: null,
      rollbackAction: null,
    },
  );

  // Failed publish with uninspected tag/release state must not assume release is absent
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
    }),
    {
      status: "publish-state-unknown",
      releasePublished: null,
      failedApps: [],
      recoveryAction: "inspect-tags-and-releases-before-recovery",
      changeType: null,
      rollbackAction: null,
    },
  );

  // Failed publish after release was already created (e.g. final main check failed after gh release create)
  // reports releasePublished: true and never recommends a material retry
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
      releaseState: "published",
    }),
    {
      status: "published-with-post-check-failure",
      releasePublished: true,
      failedApps: [],
      recoveryAction: "inspect-published-release-no-material-retry",
      changeType: null,
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );

  // Interrupted release with confirmed absent tag/release (first release) retries as material
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
      releaseState: "absent",
    }),
    {
      status: "publish-interrupted",
      releasePublished: false,
      failedApps: [],
      recoveryAction: "re-dispatch-exact-sha",
      changeType: "material",
      rollbackAction: null,
    },
  );

  // Interrupted release for an unpublished material target after a prior baseline retries as material
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
      releaseState: "absent",
    }),
    {
      status: "publish-interrupted",
      releasePublished: false,
      failedApps: [],
      recoveryAction: "re-dispatch-exact-sha",
      changeType: "material",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );

  // Interrupted release reusing the published baseline uses fix
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "skipped",
      releaseState: "absent",
    }),
    {
      status: "publish-interrupted",
      releasePublished: false,
      failedApps: [],
      recoveryAction: "re-dispatch-exact-sha",
      changeType: "fix",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );

  // Orphaned tag after publish created a Git tag before GitHub Release creation failed:
  // selectRelease fails closed for both material and fix until the orphan tag is reconciled
  for (const classification of ["material", "fix"]) {
    assert.throws(
      () => selectRelease([tag("0.1.0")], [], classification, sha),
      /Release tag without a published release/,
    );
  }
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
      releaseState: "orphan-tag",
    }),
    {
      status: "orphan-tag-conflict",
      releasePublished: false,
      failedApps: [],
      recoveryAction: "reconcile-orphan-tag-before-redispatch",
      changeType: null,
      rollbackAction: null,
    },
  );
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
      releaseState: "orphan-tag",
    }),
    {
      status: "orphan-tag-conflict",
      releasePublished: false,
      failedApps: ["com"],
      recoveryAction: "reconcile-orphan-tag-before-redispatch",
      changeType: null,
      rollbackAction: null,
    },
  );

  // First-release partial drift: net succeeds, com fails -> no tag/release, retry material re-selects 0.1.0
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
    }),
    {
      status: "partial-drift",
      releasePublished: false,
      failedApps: ["com"],
      recoveryAction: "retry-first-release-material",
      changeType: "material",
      rollbackAction: null,
    },
  );
  // Confirm idempotent retry when no tag/release was created selects 0.1.0 again
  assert.equal(selectRelease([], [], "material", sha).version, "0.1.0");

  // First-release partial drift: net fails, com succeeds
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "failure",
      comOutcome: "success",
      publishOutcome: "skipped",
    }),
    {
      status: "partial-drift",
      releasePublished: false,
      failedApps: ["net"],
      recoveryAction: "retry-first-release-material",
      changeType: "material",
      rollbackAction: null,
    },
  );

  // Post-baseline partial drift for an unpublished material target (0.1.1 after 0.1.0):
  // forward retry must remain material to complete 0.1.1; rollback is a separate choice
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
    }),
    {
      status: "partial-drift",
      releasePublished: false,
      failedApps: ["com"],
      recoveryAction: "re-dispatch-material",
      changeType: "material",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );
  // Confirm forward retry with material selects the unpublished target version 0.1.1
  assert.equal(
    selectRelease([tag("0.1.0")], [release("0.1.0")], "material", sha).version,
    "0.1.1",
  );

  // Post-baseline partial drift reusing the published baseline (0.1.0 -> 0.1.0) retries as fix
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
    }),
    {
      status: "partial-drift",
      releasePublished: false,
      failedApps: ["com"],
      recoveryAction: "re-dispatch-fix",
      changeType: "fix",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );
  // Published baseline reuse with releaseState: "published" returns partial-drift with changeType: "fix"
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
      releaseState: "published",
    }),
    {
      status: "partial-drift",
      releasePublished: true,
      failedApps: ["com"],
      recoveryAction: "re-dispatch-fix",
      changeType: "fix",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );
  // Confirm post-baseline fix reuses previous published release version
  assert.equal(
    selectRelease([tag("0.1.0")], [release("0.1.0")], "fix", sha).version,
    "0.1.0",
  );

  // Both apps failed/skipped: uploads can overwrite production before verification fails,
  // so report unverified-live-state and require per-app inspection before recovery
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      netOutcome: "failure",
      comOutcome: "failure",
    }),
    {
      status: "unverified-live-state",
      releasePublished: false,
      failedApps: ["net", "com"],
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "material",
      rollbackAction: null,
    },
  );
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "failure",
      comOutcome: "skipped",
    }),
    {
      status: "unverified-live-state",
      releasePublished: false,
      failedApps: ["net", "com"],
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "material",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "failure",
      comOutcome: "failure",
    }),
    {
      status: "unverified-live-state",
      releasePublished: false,
      failedApps: ["net", "com"],
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "fix",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );
  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      netOutcome: "failure",
      comOutcome: "failure",
      publishOutcome: "skipped",
      releaseState: "published",
    }),
    {
      status: "unverified-live-state",
      releasePublished: true,
      failedApps: ["net", "com"],
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "fix",
      rollbackAction: "revert-main-and-dispatch-fix",
    },
  );

  // Guard invariants: never allow publish=success on partial deployment, contradictory releaseState, or invalid inputs
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "failure",
        publishOutcome: "success",
      }),
    /publication is prohibited/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        previousVersion: "0.1.0",
        previousSha: oldSha,
        netOutcome: "success",
        comOutcome: "failure",
        publishOutcome: "success",
        releaseState: "published",
      }),
    /publication is prohibited/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "failure",
        publishOutcome: "skipped",
        releaseState: "published",
      }),
    /publication is prohibited/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.1",
        targetSha: sha,
        previousVersion: "0.1.0",
        previousSha: oldSha,
        netOutcome: "success",
        comOutcome: "failure",
        publishOutcome: "skipped",
        releaseState: "published",
      }),
    /publication is prohibited/,
  );
  for (const contradictingState of ["orphan-tag", "absent"]) {
    assert.throws(
      () =>
        planDualSiteRecovery({
          targetVersion: "0.1.0",
          targetSha: sha,
          netOutcome: "success",
          comOutcome: "success",
          publishOutcome: "success",
          releaseState: contradictingState,
        }),
      /contradicts a successful publish outcome/,
    );
  }
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "success",
        releaseState: "draft",
      }),
    /Invalid releaseState/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: undefined,
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "success",
      }),
    /Invalid target release identity/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: undefined,
        netOutcome: "success",
        comOutcome: "success",
      }),
    /Invalid target release identity/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        previousVersion: "0.1.0",
        previousSha: null,
        netOutcome: "success",
        comOutcome: "success",
      }),
    /must both be provided or both be null/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        previousVersion: "bad",
        previousSha: oldSha,
        netOutcome: "success",
        comOutcome: "success",
      }),
    /Invalid previous release identity/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        previousVersion: "0.1.0",
        previousSha: "bad",
        netOutcome: "success",
        comOutcome: "success",
      }),
    /Invalid previous release identity/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "cancelled",
        comOutcome: "success",
      }),
    /Invalid job outcome/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "cancelled",
      }),
    /Invalid job outcome/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: sha,
        netOutcome: "success",
        comOutcome: "success",
        publishOutcome: "cancelled",
      }),
    /Invalid job outcome/,
  );
});

test("selectRelease validates published rollback assets and retained Actions run artifacts while rejecting malformed selectors", () => {
  const fixSha = "c".repeat(40);
  const missingSha = "d".repeat(40);
  const tags = [tag("0.1.0", oldSha), tag("0.1.1", sha)];
  const releases = [
    {
      ...release("0.1.0"),
      assets: [
        { id: 1, name: `swa-site-v0.1.0-${oldSha}.zip`, state: "uploaded" },
        {
          id: 2,
          name: `swa-site-v0.1.0-${oldSha}.zip.sha256`,
          state: "uploaded",
        },
        {
          id: 5,
          name: `swa-site-v0.1.0-${fixSha}.zip`,
          digest: "sha256:abc",
        },
        { id: 6, name: `swa-site-v0.1.0-${fixSha}.zip.sha256` },
      ],
    },
    {
      ...release("0.1.1"),
      assets: [],
    },
  ];

  // Canonical tag SHA is selected by default even when a newer fix SHA asset exists
  const canonicalSelected = selectRelease(
    tags,
    releases,
    "rollback",
    sha,
    "v0.1.0",
  );
  assert.equal(canonicalSelected.version, "0.1.0");
  assert.equal(canonicalSelected.releaseSha, oldSha);
  assert.equal(canonicalSelected.source, "release-asset");
  assert.equal(canonicalSelected.assetName, `swa-site-v0.1.0-${oldSha}.zip`);
  assert.equal(
    canonicalSelected.checksumAssetName,
    `swa-site-v0.1.0-${oldSha}.zip.sha256`,
  );
  assert.match(canonicalSelected.fingerprint, /^[0-9a-f]{64}$/);

  // Explicit rollbackSha selects a specific non-tag asset from the release
  const explicitSelected = selectRelease(tags, releases, "rollback", sha, {
    rollbackTag: "v0.1.0",
    rollbackSha: fixSha,
  });
  assert.equal(explicitSelected.version, "0.1.0");
  assert.equal(explicitSelected.releaseSha, fixSha);
  assert.equal(explicitSelected.source, "release-asset");
  assert.equal(explicitSelected.assetName, `swa-site-v0.1.0-${fixSha}.zip`);
  assert.equal(
    explicitSelected.checksumAssetName,
    `swa-site-v0.1.0-${fixSha}.zip.sha256`,
  );
  assert.notEqual(explicitSelected.fingerprint, canonicalSelected.fingerprint);

  // Explicit rollbackSha missing from release fails closed
  assert.throws(
    () =>
      selectRelease(tags, releases, "rollback", sha, {
        rollbackTag: "v0.1.0",
        rollbackSha: missingSha,
      }),
    /Published release v0\.1\.0 is missing verified immutable artifact assets for d{40}/,
  );

  // Release with only non-tag assets requires explicit rollback_sha
  assert.throws(
    () =>
      selectRelease(
        [tag("0.1.0", oldSha)],
        [
          {
            ...release("0.1.0"),
            assets: [
              {
                id: 5,
                name: `swa-site-v0.1.0-${fixSha}.zip`,
                state: "uploaded",
              },
              {
                id: 6,
                name: `swa-site-v0.1.0-${fixSha}.zip.sha256`,
                state: "uploaded",
              },
            ],
          },
        ],
        "rollback",
        sha,
        "v0.1.0",
      ),
    /Specify rollback_sha to select an exact artifact revision from v0\.1\.0/,
  );

  // Ambiguous duplicate uploaded assets for the same SHA fail closed
  assert.throws(
    () =>
      selectRelease(
        [tag("0.1.0", oldSha)],
        [
          {
            ...release("0.1.0"),
            assets: [
              {
                id: 1,
                name: `swa-site-v0.1.0-${oldSha}.zip`,
                state: "uploaded",
              },
              {
                id: 2,
                name: `swa-site-v0.1.0-${oldSha}.zip`,
                state: "uploaded",
              },
              {
                id: 3,
                name: `swa-site-v0.1.0-${oldSha}.zip.sha256`,
                state: "uploaded",
              },
            ],
          },
        ],
        "rollback",
        sha,
        "v0.1.0",
      ),
    /Ambiguous immutable artifact assets on v0\.1\.0/,
  );

  // Retained Actions run artifact rollback (pre-bundle v0.1.0 run 47732869212 and fix builds)
  const validRun = {
    id: 47732869212,
    event: "workflow_dispatch",
    head_branch: "main",
    conclusion: "success",
    head_sha: oldSha,
  };
  const validArtifact = {
    id: 778899,
    name: `swa-site-${oldSha}`,
    expired: false,
    size_in_bytes: 4096,
    digest: `sha256:${"e".repeat(64)}`,
    workflow_run: {
      id: 47732869212,
      head_sha: oldSha,
    },
  };
  const runSelected = selectRelease(tags, releases, "rollback", sha, {
    rollbackTag: "v0.1.1",
    rollbackSha: oldSha,
    rollbackRunId: "47732869212",
    rollbackRun: validRun,
    runArtifacts: [
      { id: 1, name: "other-artifact", expired: false },
      validArtifact,
    ],
  });
  assert.deepEqual(runSelected, {
    version: "0.1.1",
    releaseSha: oldSha,
    source: "actions-artifact",
    artifactId: "778899",
    assetName: `swa-site-${oldSha}.zip`,
    expectedDigest: "e".repeat(64),
    fingerprint: runSelected.fingerprint,
  });
  assert.match(runSelected.fingerprint, /^[0-9a-f]{64}$/);

  // Invalid rollback_sha and rollback_run_id formats fail closed
  assert.throws(
    () =>
      selectRelease(tags, releases, "rollback", sha, {
        rollbackTag: "v0.1.0",
        rollbackSha: "not-a-sha",
      }),
    /Invalid rollback_sha/,
  );
  for (const badRunId of ["0", "01", "abc", "-5"]) {
    assert.throws(
      () =>
        selectRelease(tags, releases, "rollback", sha, {
          rollbackTag: "v0.1.0",
          rollbackRunId: badRunId,
        }),
      /Invalid rollback_run_id/,
    );
  }

  // Invalid workflow run metadata or mismatched rollback_sha fails closed
  for (const badRun of [
    null,
    { ...validRun, id: 123 },
    { ...validRun, event: "pull_request" },
    { ...validRun, head_branch: "feature" },
    { ...validRun, conclusion: "failure" },
    { ...validRun, head_sha: "bad" },
    { ...validRun, head_sha: undefined },
  ]) {
    assert.throws(
      () =>
        selectRelease(tags, releases, "rollback", sha, {
          rollbackTag: "v0.1.0",
          rollbackRunId: "47732869212",
          rollbackRun: badRun,
          runArtifacts: [validArtifact],
        }),
      /Rollback workflow run must be a successful main workflow_dispatch run/,
    );
  }
  assert.throws(
    () =>
      selectRelease(tags, releases, "rollback", sha, {
        rollbackTag: "v0.1.0",
        rollbackSha: fixSha,
        rollbackRunId: "47732869212",
        rollbackRun: validRun,
        runArtifacts: [validArtifact],
      }),
    /Rollback workflow run head_sha does not match rollback_sha/,
  );

  // Invalid, expired, missing, oversized, or duplicated run artifacts fail closed
  for (const badArtifacts of [
    null,
    [],
    [{ ...validArtifact, expired: true }],
    [validArtifact, { ...validArtifact, id: 778900 }],
    [{ ...validArtifact, id: 0 }],
    [{ ...validArtifact, digest: "md5:1234" }],
    [{ ...validArtifact, digest: undefined }],
    [{ ...validArtifact, size_in_bytes: 0 }],
    [{ ...validArtifact, size_in_bytes: 101 * 1024 * 1024 }],
    [{ ...validArtifact, workflow_run: { id: 1, head_sha: oldSha } }],
    [{ ...validArtifact, workflow_run: { id: 47732869212, head_sha: fixSha } }],
    [{ ...validArtifact, workflow_run: null }],
  ]) {
    assert.throws(
      () =>
        selectRelease(tags, releases, "rollback", sha, {
          rollbackTag: "v0.1.0",
          rollbackRunId: "47732869212",
          rollbackRun: validRun,
          runArtifacts: badArtifacts,
        }),
      /Workflow run 47732869212 has no valid retained swa-site artifact/,
    );
  }

  // Rejects rollback selector inputs when change_type is material or fix
  for (const mode of ["material", "fix"]) {
    for (const selector of [
      "v0.1.0",
      { rollbackSha: oldSha },
      { rollbackRunId: "47732869212" },
    ]) {
      assert.throws(
        () => selectRelease(tags, releases, mode, missingSha, selector),
        /Rollback selector inputs may only be specified when change_type is rollback/,
      );
    }
  }

  // Rejects missing or non-prefixed rollback_tag
  for (const badTag of ["", "0.1.0", null, {}]) {
    assert.throws(
      () => selectRelease(tags, releases, "rollback", sha, badTag),
      /Rollback requires a published release tag/,
    );
  }

  // Rejects unpublished tag
  assert.throws(
    () => selectRelease(tags, releases, "rollback", sha, "v0.1.9"),
    /Published release not found/,
  );

  // Rejects release missing verified immutable assets (e.g. legacy v0.1.1 with assets: [])
  assert.throws(
    () => selectRelease(tags, releases, "rollback", sha, "v0.1.1"),
    /missing verified immutable artifact assets; provide rollback_run_id/,
  );

  // Rejects release whose zip is missing its .sha256 sidecar or is still in starter/non-uploaded state
  for (const incompleteAssets of [
    undefined,
    [{ id: 1, name: `swa-site-v0.1.0-${oldSha}.zip`, state: "uploaded" }],
    [
      { id: 1, name: `swa-site-v0.1.0-${oldSha}.zip`, state: "starter" },
      {
        id: 2,
        name: `swa-site-v0.1.0-${oldSha}.zip.sha256`,
        state: "uploaded",
      },
    ],
  ]) {
    assert.throws(
      () =>
        selectRelease(
          [tag("0.1.0", oldSha)],
          [{ ...release("0.1.0"), assets: incompleteAssets }],
          "rollback",
          sha,
          "v0.1.0",
        ),
      /missing verified immutable artifact assets/,
    );
  }
});

test("packageReleaseAsset creates byte-identical PreviewArtifactValidator-compatible archives and rejects tampered or malformed rollback inputs", (t) => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "rollback-pkg-"));
  t.after(() => fs.rmSync(directory, { recursive: true, force: true }));

  const trustedConfigPath = path.join(
    __dirname,
    "../../www/public/staticwebapp.config.json",
  );
  const trustedConfig = fs.readFileSync(trustedConfigPath, "utf8");
  const distDir = path.join(directory, "dist");
  fs.mkdirSync(path.join(distDir, "assets"), { recursive: true });
  fs.writeFileSync(path.join(distDir, "index.html"), "<title>Jamula</title>");
  fs.writeFileSync(path.join(distDir, "404.html"), "Page not found — Jamula");
  fs.writeFileSync(path.join(distDir, "robots.txt"), "User-agent: *\nAllow: /");
  fs.writeFileSync(
    path.join(distDir, "staticwebapp.config.json"),
    trustedConfig,
  );
  fs.writeFileSync(
    path.join(distDir, "release.json"),
    JSON.stringify({
      version: "0.1.0",
      revision: oldSha,
      run: "47732869212",
      attempt: "1",
    }) + "\n",
  );
  fs.writeFileSync(
    path.join(distDir, "assets/app.js"),
    "export const ok = true;\n",
  );

  const outOne = path.join(directory, "out-1");
  const outTwo = path.join(directory, "out-2");
  const first = packageReleaseAsset(distDir, outOne, "0.1.0", oldSha);
  const second = packageReleaseAsset(distDir, outTwo, "0.1.0", oldSha);
  assert.equal(first.digest, second.digest);
  assert.deepEqual(
    fs.readFileSync(first.assetPath),
    fs.readFileSync(second.assetPath),
  );

  const verifiedAsset = verifyRollbackAsset(
    first.assetPath,
    first.checksumPath,
    "0.1.0",
    oldSha,
  );
  assert.equal(verifiedAsset.digest, first.digest);

  // Verify PreviewArtifactValidator accepts and extracts the deterministic archive byte-for-byte
  const extractedDir = path.join(directory, "extracted");
  const dotnetRoot =
    process.env.DOTNET_ROOT || path.join(os.homedir(), ".dotnet");
  const dotnetExe = fs.existsSync(
    path.join(
      dotnetRoot,
      process.platform === "win32" ? "dotnet.exe" : "dotnet",
    ),
  )
    ? path.join(
        dotnetRoot,
        process.platform === "win32" ? "dotnet.exe" : "dotnet",
      )
    : "dotnet";
  const validatorResult = spawnSync(
    dotnetExe,
    [
      "run",
      "--project",
      path.join(__dirname, "../../scripts/validation/JamulaValidation.csproj"),
      "--configuration",
      "Release",
      "--",
      "validate-artifact",
      first.assetPath,
      extractedDir,
      trustedConfigPath,
    ],
    {
      encoding: "utf8",
      env: { ...process.env, DOTNET_ROOT: dotnetRoot },
    },
  );
  assert.equal(validatorResult.status, 0, validatorResult.stderr);
  assert.deepEqual(
    fs.readFileSync(path.join(extractedDir, "release.json")),
    fs.readFileSync(path.join(distDir, "release.json")),
  );
  assert.deepEqual(
    fs.readFileSync(path.join(extractedDir, "assets/app.js")),
    fs.readFileSync(path.join(distDir, "assets/app.js")),
  );

  const restoredMeta = verifyRollbackMetadata(
    path.join(extractedDir, "release.json"),
    "0.1.0",
    oldSha,
  );
  assert.deepEqual(restoredMeta, {
    version: "0.1.0",
    revision: oldSha,
    run: "47732869212",
    attempt: "1",
  });

  // Tampered archive bytes must fail SHA-256 verification
  const tamperedZip = path.join(directory, first.assetName);
  const tamperedSha = path.join(directory, first.checksumAssetName);
  const mutatedBytes = Buffer.from(fs.readFileSync(first.assetPath));
  mutatedBytes[0] ^= 0xff;
  fs.writeFileSync(tamperedZip, mutatedBytes);
  fs.copyFileSync(first.checksumPath, tamperedSha);
  assert.throws(
    () => verifyRollbackAsset(tamperedZip, tamperedSha, "0.1.0", oldSha),
    /SHA-256 digest mismatch/,
  );

  // Malformed .sha256 sidecar, empty zip, missing files, wrong filenames, and invalid revisions fail closed
  fs.copyFileSync(first.assetPath, tamperedZip);
  fs.writeFileSync(tamperedSha, `${first.digest}  wrong-name.zip\n`);
  assert.throws(
    () => verifyRollbackAsset(tamperedZip, tamperedSha, "0.1.0", oldSha),
    /Malformed rollback SHA-256 sidecar/,
  );
  fs.writeFileSync(tamperedSha, "not-a-sha256\n");
  assert.throws(
    () => verifyRollbackAsset(tamperedZip, tamperedSha, "0.1.0", oldSha),
    /Malformed rollback SHA-256 sidecar/,
  );
  fs.writeFileSync(tamperedZip, Buffer.alloc(0));
  assert.throws(
    () => verifyRollbackAsset(tamperedZip, tamperedSha, "0.1.0", oldSha),
    /invalid size/,
  );
  assert.throws(
    () =>
      verifyRollbackAsset(
        path.join(directory, "missing", first.assetName),
        tamperedSha,
        "0.1.0",
        oldSha,
      ),
    /sidecar is missing/,
  );
  assert.throws(
    () =>
      verifyRollbackAsset(
        path.join(directory, "other.zip"),
        tamperedSha,
        "0.1.0",
        oldSha,
      ),
    /Unexpected rollback release asset filename/,
  );
  assert.throws(
    () =>
      verifyRollbackAsset(first.assetPath, first.checksumPath, "0.1.0", "bad"),
    /Invalid rollback target revision/,
  );
  assert.throws(
    () => packageReleaseAsset(distDir, outOne, "0.1.0", "bad"),
    /Invalid release revision/,
  );

  // Missing required static file and empty directory rejection
  const incompleteDir = path.join(directory, "incomplete");
  fs.mkdirSync(incompleteDir);
  assert.throws(
    () => packageReleaseAsset(incompleteDir, outOne, "0.1.0", oldSha),
    /invalid file count/,
  );
  fs.writeFileSync(path.join(incompleteDir, "index.html"), "hi");
  assert.throws(
    () => packageReleaseAsset(incompleteDir, outOne, "0.1.0", oldSha),
    /missing required static file/,
  );

  // Restored metadata validation failures
  assert.throws(
    () =>
      verifyRollbackMetadata(
        path.join(extractedDir, "release.json"),
        "0.1.0",
        "bad",
      ),
    /Invalid expected rollback revision/,
  );
  assert.throws(
    () =>
      verifyRollbackMetadata(
        path.join(extractedDir, "release.json"),
        "0.1.1",
        oldSha,
      ),
    /does not match the selected rollback release/,
  );
  const badMetaPath = path.join(directory, "bad-release.json");
  fs.writeFileSync(
    badMetaPath,
    JSON.stringify({
      version: "0.1.0",
      revision: oldSha,
      run: "1",
      attempt: "1",
      extra: true,
    }),
  );
  assert.throws(
    () => verifyRollbackMetadata(badMetaPath, "0.1.0", oldSha),
    /unexpected schema/,
  );

  // verifyArtifactDigest happy and error paths
  assert.deepEqual(verifyArtifactDigest(first.assetPath, first.digest), {
    digest: first.digest,
  });
  assert.throws(
    () => verifyArtifactDigest(first.assetPath, "not-a-digest"),
    /Invalid expected artifact SHA-256 digest/,
  );
  assert.throws(
    () => verifyArtifactDigest(first.assetPath, null),
    /Invalid expected artifact SHA-256 digest/,
  );
  assert.throws(
    () => verifyArtifactDigest(path.join(directory, "nope.zip"), first.digest),
    /Rollback artifact archive is missing/,
  );
  assert.throws(
    () => verifyArtifactDigest(tamperedZip, first.digest),
    /Rollback artifact archive has an invalid size/,
  );
  assert.throws(
    () => verifyArtifactDigest(first.assetPath, "0".repeat(64)),
    /Rollback artifact SHA-256 digest mismatch/,
  );

  // Selection field extraction and CLI commands
  const selectionJson = JSON.stringify({
    version: "0.1.0",
    releaseSha: oldSha,
    source: "actions-artifact",
    artifactId: "477328",
    assetName: first.assetName,
    checksumAssetName: first.checksumAssetName,
    expectedDigest: first.digest,
    fingerprint: "f".repeat(64),
  });
  assert.equal(
    extractSelectionField(selectionJson, "assetName"),
    first.assetName,
  );
  assert.equal(
    extractSelectionField(selectionJson, "source"),
    "actions-artifact",
  );
  assert.equal(extractSelectionField(selectionJson, "artifactId"), "477328");
  assert.equal(
    extractSelectionField(selectionJson, "expectedDigest"),
    first.digest,
  );
  assert.throws(
    () => extractSelectionField(selectionJson, "unknown"),
    /Unsupported release selection field/,
  );
  assert.throws(
    () => extractSelectionField(JSON.stringify({ version: "" }), "version"),
    /Missing release selection field/,
  );

  const cliOutput = path.join(directory, "cli-out.txt");
  const tagsJsonPath = path.join(directory, "cli-tags.json");
  const releasesJsonPath = path.join(directory, "cli-releases.json");
  const runJsonPath = path.join(directory, "cli-run.json");
  const artifactsPaginatedPath = path.join(directory, "cli-artifacts-1.json");
  const artifactsFlatArrayPath = path.join(directory, "cli-artifacts-2.json");
  fs.writeFileSync(tagsJsonPath, JSON.stringify([[tag("0.1.0", oldSha)]]));
  fs.writeFileSync(
    releasesJsonPath,
    JSON.stringify([[{ ...release("0.1.0"), assets: [] }]]),
  );
  fs.writeFileSync(
    runJsonPath,
    JSON.stringify({
      id: 47732869212,
      event: "workflow_dispatch",
      head_branch: "main",
      conclusion: "success",
      head_sha: oldSha,
    }),
  );
  const sampleRunArtifact = {
    id: 477328,
    name: `swa-site-${oldSha}`,
    expired: false,
    size_in_bytes: 1024,
    digest: `sha256:${first.digest}`,
    workflow_run: { id: 47732869212, head_sha: oldSha },
  };
  fs.writeFileSync(
    artifactsPaginatedPath,
    JSON.stringify([{ artifacts: [sampleRunArtifact] }, {}]),
  );
  fs.writeFileSync(
    artifactsFlatArrayPath,
    JSON.stringify([[sampleRunArtifact]]),
  );

  const cliLogs = [];
  runReleaseCli(
    [
      "package",
      distDir,
      path.join(directory, "cli-pkg"),
      "0.1.0",
      oldSha,
      cliOutput,
    ],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    ["selection-field", selectionJson, "releaseSha"],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    [
      "verify-rollback-asset",
      first.assetPath,
      first.checksumPath,
      "0.1.0",
      oldSha,
    ],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    ["verify-artifact-digest", first.assetPath, first.digest],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    [
      "select",
      tagsJsonPath,
      releasesJsonPath,
      "rollback",
      sha,
      "",
      "v0.1.0",
      oldSha,
      "47732869212",
      runJsonPath,
      artifactsPaginatedPath,
    ],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    [
      "select",
      tagsJsonPath,
      releasesJsonPath,
      "rollback",
      sha,
      "",
      "v0.1.0",
      "",
      "47732869212",
      runJsonPath,
      artifactsFlatArrayPath,
    ],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  runReleaseCli(
    [
      "verify-rollback-metadata",
      path.join(extractedDir, "release.json"),
      "0.1.0",
      oldSha,
      cliOutput,
    ],
    fs.appendFileSync,
    (line) => cliLogs.push(line),
  );
  assert.equal(cliLogs[1], oldSha);
  assert.equal(JSON.parse(cliLogs[3]).digest, first.digest);
  assert.equal(JSON.parse(cliLogs[4]).source, "actions-artifact");
  assert.equal(JSON.parse(cliLogs[5]).artifactId, "477328");
  const writtenOutput = fs.readFileSync(cliOutput, "utf8");
  assert.match(writtenOutput, /asset_name=swa-site-v0\.1\.0-/);
  assert.match(
    writtenOutput,
    /deployed_sha=b{40}\ndeployed_run=47732869212\nattempt=1\n/,
  );

  // Shared select-live helper and ghApiJson adapter (including > 1 MiB paginated responses)
  const largePayload = ghApiJson(
    ["api", "repos/Jamula/Jamula-www-Website/releases?per_page=100"],
    (cmd, ghArgs, options) => {
      assert.equal(cmd, "gh");
      assert.equal(ghArgs[0], "api");
      assert.equal(options.maxBuffer, 64 * 1024 * 1024);
      return childProcess.execFileSync(
        process.execPath,
        [
          "-e",
          'process.stdout.write(JSON.stringify([{ tag_name: "v0.1.0", notes: "x".repeat(1500000) }]))',
        ],
        options,
      );
    },
  );
  assert.equal(largePayload[0].tag_name, "v0.1.0");
  assert.equal(largePayload[0].notes.length, 1500000);
  assert.throws(
    () => selectReleaseFromGitHub({ GITHUB_REPOSITORY: "invalid" }),
    /Invalid GITHUB_REPOSITORY/,
  );
  assert.throws(
    () =>
      selectReleaseFromGitHub({
        GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
        CHANGE_TYPE: "rollback",
        DEPLOYMENT_SHA: sha,
        ROLLBACK_TAG: "v0.1.0",
        ROLLBACK_RUN_ID: "0",
      }),
    /Invalid rollback_run_id/,
  );

  const liveOutput = path.join(directory, "live-output.txt");
  const liveLogs = [];
  const mockQuery = (ghArgs) => {
    const endpoint = ghArgs.at(-1);
    if (endpoint.includes("/tags?")) return [[tag("0.1.0", oldSha)]];
    if (endpoint.includes("/releases?"))
      return [[{ ...release("0.1.0"), assets: [] }]];
    if (endpoint.includes("/artifacts?"))
      return [
        { artifacts: [sampleRunArtifact] },
        [sampleRunArtifact].slice(0, 0),
        {},
      ];
    return {
      id: 47732869212,
      event: "workflow_dispatch",
      head_branch: "main",
      conclusion: "success",
      head_sha: oldSha,
    };
  };
  runReleaseCli(
    ["select-live", liveOutput],
    fs.appendFileSync,
    (line) => liveLogs.push(line),
    {
      GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
      CHANGE_TYPE: "material",
      DEPLOYMENT_SHA: sha,
    },
    mockQuery,
  );
  assert.equal(JSON.parse(liveLogs[0]).version, "0.1.1");
  assert.match(
    fs.readFileSync(liveOutput, "utf8"),
    /^version=0\.1\.1\nselection=/,
  );

  runReleaseCli(
    ["select-live"],
    fs.appendFileSync,
    (line) => liveLogs.push(line),
    {
      GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
      CHANGE_TYPE: "rollback",
      DEPLOYMENT_SHA: sha,
      ROLLBACK_TAG: "v0.1.0",
      ROLLBACK_RUN_ID: "47732869212",
    },
    mockQuery,
  );
  assert.equal(JSON.parse(liveLogs[1]).source, "actions-artifact");
});

test("dual-site rollback verification and planDualSiteRecovery exact-artifact rollback mode", async (t) => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "rollback-verify-"));
  t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
  const configSource = path.join(
    __dirname,
    "../../www/public/staticwebapp.config.json",
  );
  const configPath = path.join(directory, "staticwebapp.config.json");
  const config = JSON.parse(fs.readFileSync(configSource, "utf8"));
  fs.writeFileSync(configPath, JSON.stringify(config));
  const validHeaders = Object.fromEntries(
    Object.entries(config.globalHeaders).map(([k, v]) => [k.toLowerCase(), v]),
  );
  validHeaders["strict-transport-security"] = "max-age=31536000";

  // Verify deployment start + verifyProductionSite for rollback on both net and com
  for (const app of ["net", "com"]) {
    const calls = [];
    const env = {
      GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
      GITHUB_SERVER_URL: "https://github.com",
      DEPLOYMENT_SHA: sha,
      ARTIFACT_SHA: oldSha,
      ARTIFACT_RUN_ID: "47732869212",
      RELEASE_VERSION: "0.1.0",
      GITHUB_RUN_ID: "999",
      RELEASE_ATTEMPT: "1",
      CHANGE_TYPE: "rollback",
      DEPLOYMENT_APP: app,
      DEPLOYED_URL: PRODUCTION_URLS[app],
      ARTIFACT_DIGEST: "sha256:restored",
      GITHUB_OUTPUT: path.join(directory, `${app}-out.txt`),
      GITHUB_STEP_SUMMARY: path.join(directory, `${app}-summary.md`),
    };
    execute(
      "start",
      [],
      env,
      (endpoint, body) => {
        calls.push({ endpoint, body });
        return "77";
      },
      fs.appendFileSync,
    );
    assert.equal(calls[0].body.ref, oldSha);
    assert.equal(calls[0].body.payload.deployed_sha, oldSha);
    assert.equal(calls[0].body.payload.workflow_sha, sha);
    assert.equal(calls[0].body.payload.change_type, "rollback");

    await verifyProductionSite(env, {
      configPath,
      sleep: async () => {},
      request: async (target) => {
        if (target.includes("/release.json")) {
          return {
            status: 200,
            headers: {},
            body: Buffer.from(
              JSON.stringify({
                version: "0.1.0",
                revision: oldSha,
                run: "47732869212",
                attempt: "1",
              }),
            ),
          };
        }
        if (target.endsWith("/robots.txt")) {
          return {
            status: 200,
            headers: { "content-type": "text/plain" },
            body: Buffer.alloc(0),
          };
        }
        if (target.endsWith("/__jamula_missing_route__")) {
          return {
            status: 404,
            headers: {},
            body: Buffer.from("Page not found"),
          };
        }
        return {
          status: 200,
          headers: validHeaders,
          body: Buffer.from("<title>Jamula</title>"),
        };
      },
    });
    assert.ok(
      fs
        .readFileSync(env.GITHUB_STEP_SUMMARY, "utf8")
        .includes(`Revision: \`${oldSha}\``),
    );
  }

  // Verify all 6 live hosts (both SWA origins + 4 custom domains) converge on exact rollback metadata,
  // including retrying when HTTP 200 initially serves a stale release.json on a custom domain CDN
  let firstHostFlaked = false;
  let customCdnServedStale = false;
  const hostDelays = [];
  await verifyLiveHostsMetadata(
    {
      DEPLOYMENT_SHA: sha,
      ARTIFACT_SHA: oldSha,
      ARTIFACT_RUN_ID: "47732869212",
      RELEASE_VERSION: "0.1.0",
      GITHUB_RUN_ID: "999",
      RELEASE_ATTEMPT: "1",
    },
    {
      sleep: async (ms) => hostDelays.push(ms),
      request: async (url) => {
        if (!firstHostFlaked && url.startsWith("https://jamula.net/")) {
          firstHostFlaked = true;
          return { status: 503, headers: {}, body: Buffer.alloc(0) };
        }
        if (!customCdnServedStale && url.startsWith("https://jamula.com/")) {
          customCdnServedStale = true;
          return {
            status: 200,
            headers: {},
            body: Buffer.from(
              JSON.stringify({
                version: "0.0.9",
                revision: sha,
                run: "998",
                attempt: "1",
              }),
            ),
          };
        }
        return {
          status: 200,
          headers: {},
          body: Buffer.from(
            JSON.stringify({
              version: "0.1.0",
              revision: oldSha,
              run: "47732869212",
              attempt: "1",
            }),
          ),
        };
      },
    },
  );
  assert.deepEqual(hostDelays, [10000, 10000]);

  // Verify NET_URL, COM_URL, and CUSTOM_HOSTS environment overrides are honored
  const customProbed = [];
  await verifyLiveHostsMetadata(
    {
      DEPLOYMENT_SHA: sha,
      RELEASE_VERSION: "0.1.0",
      GITHUB_RUN_ID: "999",
      RELEASE_ATTEMPT: "1",
      NET_URL: "https://net.override/",
      COM_URL: "https://com.override/",
      CUSTOM_HOSTS: "  https://one.example/   https://two.example  ",
    },
    {
      sleep: async () => {},
      request: async (url) => {
        customProbed.push(url);
        return {
          status: 200,
          headers: {},
          body: Buffer.from(
            JSON.stringify({
              version: "0.1.0",
              revision: sha,
              run: "999",
              attempt: "1",
            }),
          ),
        };
      },
    },
  );
  assert.deepEqual(customProbed, [
    "https://net.override/release.json?run=999-1",
    "https://com.override/release.json?run=999-1",
    "https://one.example/release.json?run=999-1",
    "https://two.example/release.json?run=999-1",
  ]);

  await assert.rejects(
    verifyLiveHostsMetadata(
      {
        DEPLOYMENT_SHA: sha,
        RELEASE_VERSION: "0.1.0",
        GITHUB_RUN_ID: "999",
        RELEASE_ATTEMPT: "1",
      },
      {
        hosts: ["https://jamula.com/"],
        sleep: async () => {},
        request: async () => ({
          status: 200,
          headers: {},
          body: Buffer.from(
            JSON.stringify({
              version: "0.0.9",
              revision: sha,
              run: "999",
              attempt: "1",
            }),
          ),
        }),
      },
    ),
    /Live host https:\/\/jamula\.com did not serve the expected release metadata/,
  );

  // planDualSiteRecovery exact-artifact rollback mode
  assert.equal(
    planDualSiteRecovery({
      targetVersion: "0.1.1",
      targetSha: sha,
      previousVersion: "0.1.0",
      previousSha: oldSha,
      rollbackArtifactAvailable: true,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
    }).rollbackAction,
    "dispatch-exact-artifact-rollback",
  );

  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: oldSha,
      rollbackArtifactAvailable: true,
      isRollback: true,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "success",
      releaseState: "published",
    }),
    {
      status: "converged",
      releasePublished: true,
      failedApps: [],
      recoveryAction: "none",
      changeType: null,
      rollbackAction: null,
    },
  );

  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: oldSha,
      rollbackArtifactAvailable: true,
      isRollback: true,
      netOutcome: "success",
      comOutcome: "failure",
      publishOutcome: "skipped",
      releaseState: "published",
    }),
    {
      status: "partial-drift",
      releasePublished: true,
      failedApps: ["com"],
      recoveryAction: "re-dispatch-rollback",
      changeType: "rollback",
      rollbackAction: "dispatch-exact-artifact-rollback",
    },
  );

  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: oldSha,
      rollbackArtifactAvailable: true,
      isRollback: true,
      netOutcome: "failure",
      comOutcome: "failure",
      publishOutcome: "skipped",
      releaseState: "published",
    }),
    {
      status: "unverified-live-state",
      releasePublished: true,
      failedApps: ["net", "com"],
      recoveryAction: "inspect-both-apps-before-recovery",
      changeType: "rollback",
      rollbackAction: "dispatch-exact-artifact-rollback",
    },
  );

  assert.deepEqual(
    planDualSiteRecovery({
      targetVersion: "0.1.0",
      targetSha: oldSha,
      rollbackArtifactAvailable: true,
      isRollback: true,
      netOutcome: "success",
      comOutcome: "success",
      publishOutcome: "failure",
      releaseState: "published",
    }),
    {
      status: "publish-interrupted",
      releasePublished: true,
      failedApps: [],
      recoveryAction: "re-dispatch-rollback",
      changeType: "rollback",
      rollbackAction: "dispatch-exact-artifact-rollback",
    },
  );

  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: oldSha,
        rollbackArtifactAvailable: false,
        isRollback: true,
        netOutcome: "success",
        comOutcome: "success",
        releaseState: "published",
      }),
    /requires a published release with verified immutable assets/,
  );
  assert.throws(
    () =>
      planDualSiteRecovery({
        targetVersion: "0.1.0",
        targetSha: oldSha,
        rollbackArtifactAvailable: true,
        isRollback: true,
        netOutcome: "success",
        comOutcome: "failure",
        publishOutcome: "success",
        releaseState: "published",
      }),
    /publication is prohibited/,
  );
});

test("build rollback workflow step verifies digest, attestation, and PreviewArtifactValidator before staging byte-identical dist", (t) => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/azure-static-web-apps.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  const rollbackStep = workflow
    .split("\n      - name: ")
    .find((step) => step.includes("\n        id: rollback_meta\n"));
  assert.ok(rollbackStep, "rollback_meta step must exist");
  const script = rollbackStep
    .match(/        run: \|\n([\s\S]*)/)[1]
    .replace(/^          /gm, "");

  const repoRoot = path.resolve(__dirname, "../..");
  const trustedConfigPath = path.join(
    repoRoot,
    "www/public/staticwebapp.config.json",
  );
  const trustedConfig = fs.readFileSync(trustedConfigPath, "utf8");
  const dotnetRoot =
    process.env.DOTNET_ROOT || path.join(os.homedir(), ".dotnet");
  const dotnetExe = fs.existsSync(
    path.join(
      dotnetRoot,
      process.platform === "win32" ? "dotnet.exe" : "dotnet",
    ),
  )
    ? path.join(
        dotnetRoot,
        process.platform === "win32" ? "dotnet.exe" : "dotnet",
      )
    : "dotnet";
  const validationProjectPath = path.join(
    repoRoot,
    "scripts/validation/JamulaValidation.csproj",
  );
  const validationDllPath = path.join(
    repoRoot,
    "scripts/validation/bin/Release/net11.0/JamulaValidation.dll",
  );
  if (!fs.existsSync(validationDllPath)) {
    const buildValidation = spawnSync(
      dotnetExe,
      ["build", validationProjectPath, "--configuration", "Release"],
      { encoding: "utf8", env: { ...process.env, DOTNET_ROOT: dotnetRoot } },
    );
    assert.equal(buildValidation.status, 0, buildValidation.stderr);
  }

  for (const [
    scenario,
    sourceKind,
    tamperZip,
    failAttestation,
    expectSuccess,
  ] of [
    [
      "valid attested release-asset rollback",
      "release-asset",
      false,
      false,
      true,
    ],
    ["tampered release-asset digest", "release-asset", true, false, false],
    ["failed release-asset attestation", "release-asset", false, true, false],
    [
      "valid attested actions-artifact rollback",
      "actions-artifact",
      false,
      false,
      true,
    ],
    [
      "tampered actions-artifact digest",
      "actions-artifact",
      true,
      false,
      false,
    ],
    [
      "failed actions-artifact attestation",
      "actions-artifact",
      false,
      true,
      false,
    ],
  ]) {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "rollback-step-"));
    t.after(() => fs.rmSync(directory, { recursive: true, force: true }));

    fs.mkdirSync(path.join(directory, ".github/scripts"), { recursive: true });
    fs.mkdirSync(path.join(directory, "www/public"), { recursive: true });
    fs.copyFileSync(
      path.join(__dirname, "release.mjs"),
      path.join(directory, ".github/scripts/release.mjs"),
    );
    fs.writeFileSync(
      path.join(directory, "www/public/staticwebapp.config.json"),
      trustedConfig,
    );

    const sourceDist = path.join(directory, "source-dist");
    fs.mkdirSync(sourceDist, { recursive: true });
    fs.writeFileSync(
      path.join(sourceDist, "index.html"),
      "<title>Jamula</title>",
    );
    fs.writeFileSync(
      path.join(sourceDist, "404.html"),
      "Page not found — Jamula",
    );
    fs.writeFileSync(path.join(sourceDist, "robots.txt"), "User-agent: *\n");
    fs.writeFileSync(
      path.join(sourceDist, "staticwebapp.config.json"),
      trustedConfig,
    );
    const originalMeta =
      JSON.stringify({
        version: "0.1.0",
        revision: oldSha,
        run: "47732869212",
        attempt: "1",
      }) + "\n";
    fs.writeFileSync(path.join(sourceDist, "release.json"), originalMeta);

    const releaseFixtures = path.join(directory, "release-fixtures");
    const packaged = packageReleaseAsset(
      sourceDist,
      releaseFixtures,
      "0.1.0",
      oldSha,
    );
    const actionsZipName = `swa-site-${oldSha}.zip`;
    const actionsZipPath = path.join(releaseFixtures, actionsZipName);
    fs.copyFileSync(packaged.assetPath, actionsZipPath);
    if (tamperZip) {
      const targetZipPath =
        sourceKind === "actions-artifact" ? actionsZipPath : packaged.assetPath;
      const corrupted = Buffer.from(fs.readFileSync(targetZipPath));
      corrupted[0] ^= 0xff;
      fs.writeFileSync(targetZipPath, corrupted);
    }

    const selection = JSON.stringify(
      sourceKind === "actions-artifact"
        ? {
            version: "0.1.0",
            releaseSha: oldSha,
            source: "actions-artifact",
            artifactId: "778899",
            assetName: actionsZipName,
            expectedDigest: packaged.digest,
            fingerprint: "a".repeat(64),
          }
        : {
            version: "0.1.0",
            releaseSha: oldSha,
            source: "release-asset",
            assetName: packaged.assetName,
            checksumAssetName: packaged.checksumAssetName,
            fingerprint: "a".repeat(64),
          },
    );

    const validationDllPosix = validationDllPath.replaceAll("\\", "/");
    const fixturesPosix = releaseFixtures.replaceAll("\\", "/");
    const workspacePosix = directory.replaceAll("\\", "/");
    const runnerTempPosix = path.join(directory, "tmp").replaceAll("\\", "/");
    const outputFile = path.join(directory, "github-output.txt");

    const shell = `
      gh() {
        if [[ "$1 $2" == "release download" ]]; then
          local dir=""
          while [[ $# -gt 0 ]]; do
            if [[ "$1" == "--dir" ]]; then dir="$2"; shift 2; else shift; fi
          done
          cp "$TEST_FIXTURES_DIR/$TEST_ASSET_NAME" "$dir/"
          cp "$TEST_FIXTURES_DIR/$TEST_CHECKSUM_NAME" "$dir/"
          return 0
        fi
        if [[ "$1" == "api" && "$*" == *"repos/Jamula/Jamula-www-Website/actions/artifacts/778899/zip"* ]]; then
          cat "$TEST_FIXTURES_DIR/$TEST_ACTIONS_ASSET_NAME"
          return 0
        fi
        if [[ "$1 $2" == "attestation verify" ]]; then
          [[ "$*" == *"--signer-workflow Jamula/Jamula-www-Website/.github/workflows/azure-static-web-apps.yml"* ]] || return 94
          [[ "$*" == *"--source-ref refs/heads/main"* ]] || return 95
          [[ "$*" == *"--source-digest $TEST_TARGET_SHA"* ]] || return 96
          [[ -z "\${TEST_FAIL_ATTESTATION:-}" ]] || return 93
          : > "$GITHUB_WORKSPACE/attestation-verified"
          return 0
        fi
        return 99
      }
      dotnet() {
        while [[ $# -gt 0 ]]; do
          if [[ "$1" == "--" ]]; then
            shift
            command dotnet "$TEST_VALIDATION_DLL" "$@"
            return $?
          fi
          shift
        done
        return 98
      }
      ${script}
    `;

    const result = spawnSync("bash", ["-c", shell], {
      cwd: directory,
      encoding: "utf8",
      env: {
        ...process.env,
        DOTNET_ROOT: dotnetRoot,
        PATH: `${dotnetRoot}${path.delimiter}${process.env.PATH || ""}`,
        GITHUB_REPOSITORY: "Jamula/Jamula-www-Website",
        GITHUB_WORKSPACE: workspacePosix,
        RUNNER_TEMP: runnerTempPosix,
        GITHUB_OUTPUT: outputFile,
        RELEASE_VERSION: "0.1.0",
        RELEASE_SELECTION: selection,
        TEST_FIXTURES_DIR: fixturesPosix,
        TEST_ASSET_NAME: packaged.assetName,
        TEST_CHECKSUM_NAME: packaged.checksumAssetName,
        TEST_ACTIONS_ASSET_NAME: actionsZipName,
        TEST_TARGET_SHA: oldSha,
        TEST_FAIL_ATTESTATION: failAttestation ? "1" : "",
        TEST_VALIDATION_DLL: validationDllPosix,
      },
    });
    assert.ifError(result.error);
    assert.equal(
      result.status === 0,
      expectSuccess,
      `${scenario}: ${result.stderr}`,
    );
    if (expectSuccess) {
      assert.equal(
        fs.readFileSync(path.join(directory, "www/dist/release.json"), "utf8"),
        originalMeta,
      );
      assert.equal(
        fs.readFileSync(outputFile, "utf8"),
        `deployed_sha=${oldSha}\ndeployed_run=47732869212\nattempt=1\n`,
      );
    } else {
      assert.equal(
        fs.existsSync(path.join(directory, "www/dist")),
        false,
        scenario,
      );
    }
  }
});
