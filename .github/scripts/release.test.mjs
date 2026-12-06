import assert from "node:assert/strict";
import { test } from "node:test";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import childProcess, { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import {
  selectRelease,
  metadata,
  verifyMetadata,
  runReleaseCli,
} from "./release.mjs";
import {
  api,
  execute,
  verifyProductionSite,
  planDualSiteRecovery,
  PRODUCTION_URLS,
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
    workflow.split("\n  publish:")[0],
    /permissions:\n  contents: read/,
  );
  assert.ok(
    publish.indexOf('for url in "$NET_URL" "$COM_URL"') <
      publish.indexOf("gh api --method POST"),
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
      fs.copyFileSync(
        path.join(__dirname, "release.mjs"),
        path.join(directory, ".github/scripts/release.mjs"),
      );
      const shell = `
        curl() {
          while [[ $# -gt 0 ]]; do
            if [[ "$1" == "--output" ]]; then file="$2"; shift 2; else shift; fi
          done
          printf '{"version":"%s","revision":"%s","run":"1","attempt":"1"}' "\${TEST_VERSION:-0.1.0}" "$DEPLOYMENT_SHA" > "$file"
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
              if [[ -n "\${TEST_HISTORY:-}\${TEST_EXISTING:-}" ]]; then printf '[[{"tag_name":"v0.1.0","draft":false,"prerelease":false}]]'; else printf '[[]]'; fi ;;
            *git/refs*) : > tag-created ;;
            release\\ create*) [[ -z "\${TEST_FAILURE:-}" ]] || return 1; : > release-created ;;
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
              overrides.TEST_EXISTING ? [release("0.1.0")] : [],
              overrides.CHANGE_TYPE || "material",
              sha,
            ),
          ),
        },
      });
      assert.ifError(result.error);
      assert.equal(
        result.status === 0,
        ["success", "fix reuse"].includes(scenario),
        result.stderr,
      );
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
