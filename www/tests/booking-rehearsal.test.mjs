import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { fileURLToPath } from "node:url";
import {
  fixturePath,
  parseRehearsal,
  runRehearsalCli,
  validateRehearsal,
} from "../scripts/booking-rehearsal.mjs";

const script = fileURLToPath(new URL("../scripts/booking-rehearsal.mjs", import.meta.url));
const wwwRoot = fileURLToPath(new URL("../", import.meta.url));
const repoRoot = fileURLToPath(new URL("../../", import.meta.url));
const fixture = parseRehearsal(await readFile(fixturePath, "utf8"));
const clone = () => structuredClone(fixture);

function invalid(change, pattern) {
  const packet = clone();
  change(packet);
  assert.throws(() => validateRehearsal(packet), pattern);
}

test("booking fixture passes offline and explicitly does not verify a vendor", () => {
  assert.deepEqual(validateRehearsal(fixture), {
    fixtureId: "m04-synthetic-r0",
    mode: "offline-fixture",
    status: "valid",
    liveVerification: "not-performed",
  });
  const packet = clone();
  packet.crm.exported[0] = Object.fromEntries(Object.entries(packet.crm.exported[0]).reverse());
  assert.equal(validateRehearsal(packet).status, "valid");
});

test("booking rejects non-UTC dates, invalid schemas and duplicate event IDs without echoing input", () => {
  for (const value of [
    "2026-12-21",
    "2026-12-21T00:00:00+00:00",
    "2026-02-30T00:00:00Z",
    "invalid",
  ]) {
    invalid((p) => {
      p.observedAt = value;
    }, /observedAt: (expected|invalid) UTC timestamp/);
  }
  invalid((p) => {
    p.schemaVersion = 2;
  }, /schemaVersion: unsupported/);
  invalid((p) => {
    p.mode = "production";
  }, /mode: expected/);
  invalid((p) => {
    p.operator = "person@example.com";
  }, /operator: expected opaque/);
  invalid((p) => {
    p.booking.events[1].id = p.booking.events[0].id;
  }, /id: duplicate/);
  invalid((p) => {
    p.booking.events[1].receivedAt = p.booking.events[0].receivedAt;
  }, /strict FIFO/);
  invalid((p) => {
    p.booking.events[0].slotEnd = p.booking.events[0].slotStart;
  }, /must follow slot start/);
  invalid((p) => {
    p.booking.events = [];
  }, /expected nonempty array/);
  invalid((p) => {
    p.booking.leadHours = 23;
  }, /minimum is 24 hours/);
  invalid((p) => {
    p.booking.events[0].slotStart = "2026-12-22T09:00:00Z";
    p.booking.events[0].slotEnd = "2026-12-22T09:30:00Z";
  }, /below 24 hours/);
  invalid((p) => {
    p.booking.events[0].kind = "cancel";
  }, /no active booking/);
  invalid((p) => {
    p.booking.events[0].channel = "phone";
  }, /channel: expected/);
  invalid((p) => {
    p.booking.events[0].decision = "maybe";
  }, /decision: expected/);
  assert.throws(
    () => parseRehearsal('{"private":"do-not-echo@example.com"'),
    /invalid JSON \(contents not echoed\)/
  );
  assert.throws(() => validateRehearsal([]), /packet: expected object/);
  assert.throws(() => validateRehearsal({}), /schemaVersion: missing field/);
  invalid((p) => {
    p.secret = "do-not-echo@example.com";
  }, /packet: unknown field/);
});

test("unknown field names are sanitized at root and nested paths and in CLI errors", async () => {
  for (const [path, add] of [
    ["packet", (packet, key) => (packet[key] = "private")],
    ["booking.events[0]", (packet, key) => (packet.booking.events[0][key] = "private")],
  ]) {
    const key = "do-not-echo@example.test";
    const packet = clone();
    add(packet, key);
    const message = `${path}: unknown field (do not include personal data)`;
    assert.throws(() => validateRehearsal(packet), { message });
    const errors = [];
    assert.equal(
      await runRehearsalCli(["--fixture"], {
        stdout: () => assert.fail("invalid packet must not produce stdout"),
        stderr: (line) => errors.push(line),
        read: async () => JSON.stringify(packet),
      }),
      1
    );
    assert.deepEqual(errors, [message]);
    assert.equal(errors[0].includes(key), false);
  }
});

test("booking enforces overlap, FIFO winner, and correct reschedule/cancel transitions", () => {
  invalid((p) => {
    p.booking.events[1].decision = "confirmed";
  }, /already occupied/);
  invalid((p) => {
    p.booking.events[1].slotStart = "2026-12-23T10:15:00Z";
    p.booking.events[1].slotEnd = "2026-12-23T10:45:00Z";
    p.booking.events[1].decision = "confirmed";
  }, /already occupied/);
  invalid((p) => {
    p.booking.events[1].slotStart = "2026-12-23T15:00:00Z";
    p.booking.events[1].slotEnd = "2026-12-23T15:30:00Z";
  }, /conflict must have an earlier/);
  invalid((p) => {
    p.booking.events[3].slotStart = p.booking.events[0].slotStart;
    p.booking.events[3].slotEnd = p.booking.events[0].slotEnd;
  }, /reschedule must change slot/);
  invalid((p) => {
    p.booking.events[3].kind = "book";
  }, /already has a booking/);
  invalid((p) => {
    p.booking.events[4].decision = "conflict";
  }, /cancellation must be confirmed/);
  invalid((p) => {
    p.booking.events[4].slotStart = "2026-12-23T12:05:00Z";
  }, /cancellation must match/);
  invalid((p) => {
    p.booking.events = p.booking.events.filter((event) => event.kind !== "cancel");
  }, /missing cancel scenario/);
  invalid((p) => {
    p.booking.events = p.booking.events.filter((event) => event.decision !== "conflict");
  }, /missing conflict scenario/);
  const packet = clone();
  packet.booking.events[3].slotStart = "2026-12-23T11:00:00Z";
  packet.booking.events[3].slotEnd = "2026-12-23T11:30:00Z";
  packet.booking.events[3].decision = "conflict";
  packet.booking.events[4].slotStart = "2026-12-23T10:00:00Z";
  packet.booking.events[4].slotEnd = "2026-12-23T10:30:00Z";
  assert.throws(() => validateRehearsal(packet), /missing reschedule scenario/);
  packet.booking.events.push({
    ...packet.booking.events[3],
    id: "rebook",
    kind: "reschedule",
    receivedAt: "2026-12-23T12:00:00Z",
    slotStart: "2026-12-25T10:00:00Z",
    slotEnd: "2026-12-25T10:30:00Z",
    decision: "confirmed",
  });
  assert.throws(() => validateRehearsal(packet), /no active booking/);
  packet.booking.events.splice(4, 1);
  packet.booking.events.push({
    ...packet.booking.events[3],
    id: "cancel-again",
    kind: "cancel",
    receivedAt: "2026-12-25T09:50:00Z",
    slotStart: "2026-12-25T10:00:00Z",
    slotEnd: "2026-12-25T10:30:00Z",
    decision: "confirmed",
  });
  assert.equal(validateRehearsal(packet).status, "valid");
});

test("rescheduling may overlap its own slot but must retain it when another subject conflicts", () => {
  const packet = clone();
  packet.booking.events[3].slotStart = "2026-12-23T10:15:00Z";
  packet.booking.events[3].slotEnd = "2026-12-23T10:45:00Z";
  packet.booking.events[4].receivedAt = "2026-12-23T10:10:00Z";
  packet.booking.events[4].slotStart = packet.booking.events[3].slotStart;
  packet.booking.events[4].slotEnd = packet.booking.events[3].slotEnd;
  assert.equal(validateRehearsal(packet).status, "valid");

  const conflict = clone();
  conflict.booking.events[3].slotStart = "2026-12-23T10:15:00Z";
  conflict.booking.events[3].slotEnd = "2026-12-23T11:15:00Z";
  assert.throws(() => validateRehearsal(conflict), /slot is already occupied/);
  conflict.booking.events[3].decision = "conflict";
  conflict.booking.events.splice(4, 0, {
    ...conflict.booking.events[3],
    id: "retry-reschedule",
    receivedAt: "2026-12-22T09:00:00Z",
    slotStart: "2026-12-23T12:00:00Z",
    slotEnd: "2026-12-23T12:30:00Z",
    decision: "confirmed",
  });
  assert.equal(validateRehearsal(conflict).status, "valid");
});

test("CRM detects missing or changed export fields, reimport and cross-subject deletion failures", () => {
  invalid((p) => {
    p.crm.leads[0].marketingConsent = true;
  }, /marketingConsent: expected false/);
  invalid((p) => {
    p.crm.leads[0].purpose = "marketing";
  }, /purpose: expected booking-follow-up/);
  invalid((p) => {
    p.crm.leads[0].subject = "unknown";
  }, /lead has no matching booking/);
  invalid((p) => {
    p.crm.leads[0].followUpAt = "2026-12-21T09:59:00Z";
  }, /follow-up predates confirmed booking/);
  invalid((p) => {
    p.crm.leads[1].subject = p.crm.leads[0].subject;
  }, /duplicate lead/);
  invalid((p) => {
    p.crm.leads.pop();
  }, /missing booking subject/);
  invalid((p) => {
    p.crm.exported[0].followUpAt = "2026-12-23T13:05:00Z";
  }, /export differs from lead/);
  invalid((p) => {
    p.crm.exported[1].subject = p.crm.exported[0].subject;
  }, /duplicate export/);
  invalid((p) => {
    p.crm.exported.pop();
  }, /export is incomplete/);
  invalid((p) => {
    p.crm.reimported[0].noticeVersion = "notice-v2";
  }, /reimport differs/);
  invalid((p) => {
    p.crm.reimported[1].subject = p.crm.reimported[0].subject;
  }, /duplicate reimport/);
  invalid((p) => {
    p.crm.reimported.pop();
  }, /reimport is incomplete/);
  invalid((p) => {
    p.crm.deletion.subject = "unknown";
  }, /subject and control must have leads/);
  invalid((p) => {
    p.crm.deletion.controlSubject = p.crm.deletion.subject;
  }, /must differ from subject/);
  invalid((p) => {
    p.crm.deletion.subjectPresent = true;
  }, /subjectPresent: expected false/);
  invalid((p) => {
    p.crm.deletion.controlPresent = false;
  }, /controlPresent: expected true/);
  invalid((p) => {
    p.crm.deletion.sharedMailbox = "deleted";
  }, /sharedMailbox: expected preserved/);
  for (const backupDays of [-1, 36, 3.5, "35"]) {
    invalid((p) => {
      p.crm.deletion.backupDays = backupDays;
    }, /backupDays: must be an integer/);
  }
  invalid((p) => {
    p.crm.deletion.tombstoneId = "person@example.com";
  }, /tombstoneId: expected opaque/);
});

test("external gates and fallback never pass from offline or unverified assertions", () => {
  invalid((p) => {
    p.fallback.availableBeforeProvider = false;
  }, /availableBeforeProvider: expected true/);
  invalid((p) => {
    p.fallback.address = "real@example.com";
  }, /synthetic example.test address/);
  invalid((p) => {
    p.fallback.delivery.status = "passed";
    p.fallback.delivery.evidence = "test";
  }, /offline fixture must not claim live evidence/);
  invalid((p) => {
    p.fallback.delivery.evidence = "test";
  }, /not-tested must not claim evidence/);
  invalid((p) => {
    p.controls.mfa.status = "blocked";
  }, /status requires an opaque evidence ID/);
  invalid((p) => {
    p.controls.mfa.evidence = "private@example.com";
  }, /opaque evidence ID or null/);
  invalid((p) => {
    delete p.controls.nvdaFirefox;
  }, /controls.nvdaFirefox: missing field/);
  invalid((p) => {
    p.candidates.scheduler = "cal";
  }, /offline fixture must use not-selected/);

  const live = clone();
  live.mode = "live-sandbox";
  live.candidates = { crm: "crm-candidate", scheduler: "scheduler-candidate" };
  for (const gate of [
    ...Object.values(live.controls),
    live.fallback.commercialEntitlement,
    live.fallback.delivery,
    live.fallback.manualReschedule,
    live.fallback.manualCancel,
  ]) {
    gate.status = "passed";
    gate.evidence = "sanitized-reference";
  }
  assert.deepEqual(validateRehearsal(live), {
    fixtureId: "m04-synthetic-r0",
    mode: "live-sandbox",
    status: "valid",
    liveVerification: "not-performed",
  });
  live.controls.mfa.status = "blocked";
  assert.throws(() => validateRehearsal(live), /live-sandbox evidence must pass/);
  live.controls.mfa.status = "passed";
  live.candidates.scheduler = "not-selected";
  assert.throws(() => validateRehearsal(live), /live sandbox requires named candidates/);
});

test("CLI runs checked-in fixture and custom input offline; failures are sanitized", async () => {
  const lines = [];
  const errors = [];
  const io = { stdout: (line) => lines.push(line), stderr: (line) => errors.push(line) };
  assert.equal(await runRehearsalCli(["--fixture"], io), 0);
  assert.equal(JSON.parse(lines[0]).liveVerification, "not-performed");
  assert.equal(await runRehearsalCli(["--verify", fixturePath], io), 0);
  assert.equal(await runRehearsalCli(["--verify", "missing.json"], io), 1);
  assert.equal(await runRehearsalCli(["--verify", "--fixture"], io), 1);
  assert.equal(await runRehearsalCli(["--unknown"], io), 1);
  assert.equal(
    await runRehearsalCli(["--fixture"], { ...io, read: async () => "bad private content" }),
    1
  );
  assert.deepEqual(errors, [
    "input: could not read file",
    "usage: node www/scripts/booking-rehearsal.mjs --fixture | --verify <path>",
    "usage: node www/scripts/booking-rehearsal.mjs --fixture | --verify <path>",
    "packet: invalid JSON (contents not echoed)",
  ]);
  for (const [cwd, fixtureArgument] of [
    [repoRoot, "www/tests/fixtures/m04-booking-rehearsal.json"],
    [wwwRoot, "tests/fixtures/m04-booking-rehearsal.json"],
  ]) {
    const options = { cwd, encoding: "utf8" };
    const output = spawnSync(process.execPath, [script, "--fixture"], options);
    assert.equal(output.status, 0, output.stderr);
    assert.equal(JSON.parse(output.stdout).status, "valid");
    const custom = spawnSync(process.execPath, [script, "--verify", fixtureArgument], options);
    assert.equal(custom.status, 0, custom.stderr);
    assert.equal(JSON.parse(custom.stdout).status, "valid");
    const failure = spawnSync(process.execPath, [script, "--unknown"], options);
    assert.equal(failure.status, 1);
    assert.match(failure.stderr, /usage:/);
  }
});
