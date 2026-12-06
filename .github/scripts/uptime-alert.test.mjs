import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { escalate, resolveOperationalMilestone } from "./uptime-alert.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function fixture(issues = [], milestones = []) {
  const created = [];
  const listForRepo = () => {};
  const listMilestones = () => {};
  const repo = { owner: "Jamula", repo: "Jamula-www-Website" };
  const github = {
    rest: {
      issues: {
        listForRepo,
        listMilestones,
        create: async (input) => {
          created.push(input);
          return { data: { number: 42, html_url: "https://example.test/42" } };
        },
      },
    },
    paginate: async (method, options) => {
      if (method === listForRepo) {
        assert.deepEqual(options, { ...repo, state: "open", per_page: 100 });
        return issues;
      }
      if (method === listMilestones) {
        assert.deepEqual(options, { ...repo, state: "open", per_page: 100 });
        return milestones;
      }
      throw new Error("Unexpected paginate target");
    },
  };
  return { github, repo, created };
}

test("creates an actionable alert with exact title for a scheduled failure", async () => {
  const f = fixture();
  const result = await escalate(
    f.github,
    f.repo,
    "https://example.test/run/123",
  );
  assert.equal(result.number, 42);
  assert.equal(f.created.length, 1);
  assert.equal(f.created[0].title, "Scheduled hostname monitor failure");
  assert.equal(f.created[0].milestone, undefined);
  assert.match(f.created[0].body, /https:\/\/example\.test\/run\/123/);
  assert.match(
    f.created[0].body,
    /close this issue only when the failure is resolved/,
  );
  assert.match(
    f.created[0].body,
    /Do not deploy without separate authorization/,
  );
});

test("assigns new alerts to the active operational milestone without breaking deduplication", async () => {
  const milestones = [
    { number: 9, title: "M02 - CI modernization" },
    { number: 5, title: "M01 - Public website launch & buyer trust" },
    { number: 7, title: "M01-alt" },
    { number: 0, title: "M01 - Invalid number" },
  ];
  const f = fixture([], milestones);
  await escalate(f.github, f.repo, "https://example.test/run/456");
  assert.equal(f.created.length, 1);
  assert.equal(f.created[0].title, "Scheduled hostname monitor failure");
  assert.equal(f.created[0].milestone, 5);

  // Deduplication still reuses the existing authentic alert even when an active milestone exists.
  const existingAlert = {
    number: 204,
    title: "Scheduled hostname monitor failure",
    body: "<!-- jamula-uptime-monitor-alert -->\nExisting failure",
    user: { login: "github-actions[bot]" },
    html_url: "https://example.test/204",
  };
  const dedup = fixture([existingAlert], milestones);
  const reused = await escalate(
    dedup.github,
    dedup.repo,
    "https://example.test/run/789",
  );
  assert.equal(reused, existingAlert);
  assert.deepEqual(dedup.created, []);

  // Supports explicit milestone override, opt-out (null), exact prefix match, and hyphen prefix match.
  const explicit = fixture([], milestones);
  await escalate(explicit.github, explicit.repo, "https://example.test/run/1", {
    milestone: 12,
  });
  assert.equal(explicit.created[0].milestone, 12);

  const optOut = fixture([], milestones);
  await escalate(optOut.github, optOut.repo, "https://example.test/run/2", {
    milestone: null,
  });
  assert.equal("milestone" in optOut.created[0], false);

  const exactPrefix = fixture([], [{ number: 3, title: "M01" }]);
  assert.equal(
    await resolveOperationalMilestone(exactPrefix.github, exactPrefix.repo),
    3,
  );
  const hyphenPrefix = fixture([], [{ number: 4, title: "M01-ops" }]);
  assert.equal(
    await resolveOperationalMilestone(hyphenPrefix.github, hyphenPrefix.repo),
    4,
  );
});

test("degrades safely when milestone lookup is unavailable or fails", async () => {
  assert.equal(
    await resolveOperationalMilestone(null, { owner: "o", repo: "r" }),
    undefined,
  );
  const noMethod = fixture();
  delete noMethod.github.rest.issues.listMilestones;
  await escalate(noMethod.github, noMethod.repo, "https://example.test/run/a");
  assert.equal(noMethod.created.length, 1);
  assert.equal("milestone" in noMethod.created[0], false);

  const failingLookup = fixture();
  const basePaginate = failingLookup.github.paginate;
  failingLookup.github.paginate = async (method, options) => {
    if (method === failingLookup.github.rest.issues.listMilestones) {
      throw new Error("milestones unavailable");
    }
    return basePaginate(method, options);
  };
  await escalate(
    failingLookup.github,
    failingLookup.repo,
    "https://example.test/run/b",
  );
  assert.equal(failingLookup.created.length, 1);
  assert.equal("milestone" in failingLookup.created[0], false);
});

test("uptime-apex-monitor alert job requires no additional workflow permissions", () => {
  const workflow = fs
    .readFileSync(
      path.join(__dirname, "../workflows/uptime-apex-monitor.yml"),
      "utf8",
    )
    .replace(/\r\n/g, "\n");
  const alertJob = workflow.split("\n  alert:")[1];
  const permissions = alertJob
    .split("    permissions:\n")[1]
    .split("    steps:\n")[0];
  assert.equal(permissions.trim(), "contents: read\n      issues: write");
});

test("reuses the existing bot alert and ignores lookalike issues and pull requests", async () => {
  const alert = {
    title: "Scheduled hostname monitor failure",
    body: "<!-- jamula-uptime-monitor-alert -->",
    user: { login: "github-actions[bot]" },
    html_url: "https://example.test/existing",
  };
  const f = fixture([
    { ...alert, user: { login: "someone-else" } },
    { ...alert, pull_request: {} },
    { ...alert, body: "unrelated" },
    alert,
  ]);
  assert.equal(
    await escalate(f.github, f.repo, "https://example.test/run"),
    alert,
  );
  assert.deepEqual(f.created, []);
});

test("creates a fresh alert when no authentic open alert exists", async () => {
  const f = fixture([{ title: "Other", user: null, body: null }]);
  await escalate(f.github, f.repo, "https://example.test/run");
  assert.equal(f.created.length, 1);
});

test("surfaces API failures instead of reporting successful escalation", async () => {
  const f = fixture();
  f.github.paginate = async () => {
    throw new Error("list failed");
  };
  await assert.rejects(
    escalate(f.github, f.repo, "https://example.test/run"),
    /list failed/,
  );
  f.github.paginate = async () => [];
  f.github.rest.issues.create = async () => {
    throw new Error("create failed");
  };
  await assert.rejects(
    escalate(f.github, f.repo, "https://example.test/run"),
    /create failed/,
  );
});
