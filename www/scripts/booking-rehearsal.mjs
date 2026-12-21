import { readFile } from "node:fs/promises";
import { resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const fixtureUrl = new URL("../tests/fixtures/m04-booking-rehearsal.json", import.meta.url);
const modes = ["offline-fixture", "live-sandbox"];
const controls = [
  "mfa",
  "leastPrivilege",
  "recordingOff",
  "transcriptionOff",
  "smsOff",
  "aiOff",
  "enrichmentOff",
  "subjectPurge",
  "backupPurge",
  "keyboard",
  "nvdaFirefox",
  "nvdaChromium",
  "voiceOverIos",
  "voiceOverMacos",
  "reflow320",
  "fallbackAccessibility",
  "providerExit",
];
const identifier = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
const timestamp = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/;

function fail(path, message) {
  throw new Error(`${path}: ${message}`);
}

function object(value, path) {
  if (!value || typeof value !== "object" || Array.isArray(value)) fail(path, "expected object");
}

function keys(value, expected, path) {
  object(value, path);
  for (const key of Object.keys(value)) {
    if (!expected.includes(key))
      fail(`${path}.${key}`, "unknown field (do not include personal data)");
  }
  for (const key of expected) {
    if (!Object.hasOwn(value, key)) fail(`${path}.${key}`, "missing field");
  }
}

function text(value, path) {
  if (typeof value !== "string" || !identifier.test(value))
    fail(path, "expected opaque lowercase ID");
}

function date(value, path) {
  if (typeof value !== "string" || !timestamp.test(value)) fail(path, "expected UTC timestamp");
  const time = Date.parse(value);
  if (!Number.isFinite(time) || new Date(time).toISOString() !== value.replace("Z", ".000Z")) {
    fail(path, "invalid UTC timestamp");
  }
  return time;
}

function choice(value, options, path) {
  if (!options.includes(value)) fail(path, `expected ${options.join(" or ")}`);
}

function boolean(value, expected, path) {
  if (value !== expected) fail(path, `expected ${expected}`);
}

function list(value, path) {
  if (!Array.isArray(value) || value.length === 0) fail(path, "expected nonempty array");
}

function evidence(value, path) {
  if (value !== null && (typeof value !== "string" || !identifier.test(value))) {
    fail(path, "expected opaque evidence ID or null");
  }
}

function gate(value, mode, path) {
  keys(value, ["status", "evidence"], path);
  choice(value.status, ["not-tested", "passed", "blocked"], `${path}.status`);
  evidence(value.evidence, `${path}.evidence`);
  if (value.status === "not-tested" && value.evidence !== null) {
    fail(`${path}.evidence`, "not-tested must not claim evidence");
  }
  if (value.status !== "not-tested" && value.evidence === null) {
    fail(`${path}.evidence`, "status requires an opaque evidence ID");
  }
  if (mode === "offline-fixture" && value.status !== "not-tested") {
    fail(`${path}.status`, "offline fixture must not claim live evidence");
  }
  if (mode === "live-sandbox" && value.status !== "passed") {
    fail(`${path}.status`, "live-sandbox evidence must pass");
  }
}

function validateBookings(value) {
  keys(value, ["leadHours", "events"], "booking");
  if (value.leadHours !== 24) fail("booking.leadHours", "equal-service minimum is 24 hours");
  list(value.events, "booking.events");
  const bookings = new Map();
  const firstBookings = new Map();
  const slots = new Map();
  const seen = new Set();
  const kinds = new Set();
  let previous = -Infinity;
  for (const [index, event] of value.events.entries()) {
    const path = `booking.events[${index}]`;
    keys(
      event,
      ["id", "subject", "channel", "kind", "receivedAt", "slotStart", "slotEnd", "decision"],
      path
    );
    text(event.id, `${path}.id`);
    text(event.subject, `${path}.subject`);
    choice(event.channel, ["web", "email"], `${path}.channel`);
    choice(event.kind, ["book", "reschedule", "cancel"], `${path}.kind`);
    choice(event.decision, ["confirmed", "conflict"], `${path}.decision`);
    if (seen.has(event.id)) fail(`${path}.id`, "duplicate booking event ID");
    seen.add(event.id);
    const received = date(event.receivedAt, `${path}.receivedAt`);
    const start = date(event.slotStart, `${path}.slotStart`);
    const end = date(event.slotEnd, `${path}.slotEnd`);
    if (end <= start) fail(`${path}.slotEnd`, "must follow slot start");
    if (received <= previous) fail(`${path}.receivedAt`, "events must be in strict FIFO order");
    previous = received;
    if (event.kind !== "cancel" && start - received < value.leadHours * 3600000) {
      fail(`${path}.slotStart`, "regular booking lead time is below 24 hours");
    }
    const current = bookings.get(event.subject);
    if (event.kind === "book" && current) {
      fail(`${path}.kind`, "subject already has a booking; use reschedule");
    }
    if (event.kind !== "book" && !current) fail(`${path}.kind`, "no active booking for subject");
    if (event.kind === "cancel" && event.decision !== "confirmed") {
      fail(`${path}.decision`, "cancellation must be confirmed");
    }
    if (event.kind === "cancel" && (current.start !== start || current.end !== end)) {
      fail(`${path}.slotStart`, "cancellation must match active slot");
    }
    if (event.kind === "reschedule" && current.start === start && current.end === end) {
      fail(`${path}.slotStart`, "reschedule must change slot");
    }
    if (event.kind === "cancel") {
      slots.delete(current.start);
      bookings.set(event.subject, null);
      kinds.add("cancel");
      continue;
    }
    const occupied = [...slots.values()].find((slot) => start < slot.end && end > slot.start);
    if (occupied && occupied.subject === event.subject) {
      fail(`${path}.slotStart`, "overlapping own active slot");
    }
    if (event.decision === "conflict") {
      if (!occupied) fail(`${path}.decision`, "conflict must have an earlier confirmed slot");
      kinds.add("conflict");
      continue;
    }
    if (occupied) fail(`${path}.decision`, "slot is already occupied");
    if (current) slots.delete(current.start);
    if (event.kind === "book" && !firstBookings.has(event.subject)) {
      firstBookings.set(event.subject, received);
    }
    const next = { subject: event.subject, channel: event.channel, start, end };
    bookings.set(event.subject, next);
    slots.set(start, next);
    kinds.add(event.kind);
  }
  for (const kind of ["book", "reschedule", "cancel", "conflict"]) {
    if (!kinds.has(kind)) fail("booking.events", `missing ${kind} scenario`);
  }
  return firstBookings;
}

function validateLead(value, path) {
  keys(
    value,
    ["subject", "purpose", "noticeVersion", "marketingConsent", "owner", "followUpAt"],
    path
  );
  text(value.subject, `${path}.subject`);
  choice(value.purpose, ["booking-follow-up"], `${path}.purpose`);
  text(value.noticeVersion, `${path}.noticeVersion`);
  boolean(value.marketingConsent, false, `${path}.marketingConsent`);
  text(value.owner, `${path}.owner`);
  date(value.followUpAt, `${path}.followUpAt`);
}

function same(a, b) {
  return Boolean(a && b) && Object.keys(a).every((key) => a[key] === b[key]);
}

function validateCrm(value, subjects) {
  keys(value, ["leads", "exported", "reimported", "deletion"], "crm");
  list(value.leads, "crm.leads");
  const leads = new Map();
  for (const [index, lead] of value.leads.entries()) {
    const path = `crm.leads[${index}]`;
    validateLead(lead, path);
    if (!subjects.has(lead.subject))
      fail(`${path}.subject`, "lead has no matching booking subject");
    if (date(lead.followUpAt, `${path}.followUpAt`) < subjects.get(lead.subject)) {
      fail(`${path}.followUpAt`, "follow-up predates confirmed booking");
    }
    if (leads.has(lead.subject)) fail(`${path}.subject`, "duplicate lead");
    leads.set(lead.subject, lead);
  }
  if (leads.size !== subjects.size) fail("crm.leads", "missing booking subject");
  list(value.exported, "crm.exported");
  list(value.reimported, "crm.reimported");
  const exported = new Set();
  for (const [index, row] of value.exported.entries()) {
    const path = `crm.exported[${index}]`;
    validateLead(row, path);
    if (exported.has(row.subject)) fail(`${path}.subject`, "duplicate export subject");
    exported.add(row.subject);
    if (!same(row, leads.get(row.subject))) fail(path, "export differs from lead");
  }
  if (exported.size !== leads.size) fail("crm.exported", "export is incomplete");
  const reimported = new Set();
  for (const [index, row] of value.reimported.entries()) {
    const path = `crm.reimported[${index}]`;
    validateLead(row, path);
    if (reimported.has(row.subject)) fail(`${path}.subject`, "duplicate reimport subject");
    reimported.add(row.subject);
    if (!same(row, leads.get(row.subject))) fail(path, "reimport differs from lead");
  }
  if (reimported.size !== leads.size) fail("crm.reimported", "reimport is incomplete");
  const deletion = value.deletion;
  keys(
    deletion,
    [
      "subject",
      "controlSubject",
      "subjectPresent",
      "controlPresent",
      "sharedMailbox",
      "backupDays",
      "tombstoneId",
    ],
    "crm.deletion"
  );
  text(deletion.subject, "crm.deletion.subject");
  text(deletion.controlSubject, "crm.deletion.controlSubject");
  if (!leads.has(deletion.subject) || !leads.has(deletion.controlSubject)) {
    fail("crm.deletion", "subject and control must have leads");
  }
  if (deletion.subject === deletion.controlSubject)
    fail("crm.deletion.controlSubject", "must differ from subject");
  boolean(deletion.subjectPresent, false, "crm.deletion.subjectPresent");
  boolean(deletion.controlPresent, true, "crm.deletion.controlPresent");
  choice(deletion.sharedMailbox, ["preserved"], "crm.deletion.sharedMailbox");
  if (
    !Number.isInteger(deletion.backupDays) ||
    deletion.backupDays < 0 ||
    deletion.backupDays > 35
  ) {
    fail("crm.deletion.backupDays", "must be an integer from 0 through 35");
  }
  text(deletion.tombstoneId, "crm.deletion.tombstoneId");
}

function validateFallback(value, mode) {
  keys(
    value,
    [
      "availableBeforeProvider",
      "address",
      "commercialEntitlement",
      "delivery",
      "manualReschedule",
      "manualCancel",
    ],
    "fallback"
  );
  boolean(value.availableBeforeProvider, true, "fallback.availableBeforeProvider");
  if (typeof value.address !== "string" || !/^[a-z0-9-]+@example\.test$/.test(value.address)) {
    fail("fallback.address", "use a synthetic example.test address; never include a real mailbox");
  }
  for (const key of ["commercialEntitlement", "delivery", "manualReschedule", "manualCancel"]) {
    gate(value[key], mode, `fallback.${key}`);
  }
}

export function validateRehearsal(value) {
  keys(
    value,
    [
      "schemaVersion",
      "fixtureId",
      "mode",
      "observedAt",
      "operator",
      "candidates",
      "booking",
      "crm",
      "fallback",
      "controls",
    ],
    "packet"
  );
  if (value.schemaVersion !== 1) fail("schemaVersion", "unsupported schema version");
  text(value.fixtureId, "fixtureId");
  choice(value.mode, modes, "mode");
  date(value.observedAt, "observedAt");
  text(value.operator, "operator");
  keys(value.candidates, ["crm", "scheduler"], "candidates");
  text(value.candidates.crm, "candidates.crm");
  text(value.candidates.scheduler, "candidates.scheduler");
  if (
    value.mode === "offline-fixture" &&
    (value.candidates.crm !== "not-selected" || value.candidates.scheduler !== "not-selected")
  ) {
    fail("candidates", "offline fixture must use not-selected");
  }
  if (
    value.mode === "live-sandbox" &&
    (value.candidates.crm === "not-selected" || value.candidates.scheduler === "not-selected")
  ) {
    fail("candidates", "live sandbox requires named candidates, not final vendor selection");
  }
  const subjects = validateBookings(value.booking);
  validateCrm(value.crm, subjects);
  validateFallback(value.fallback, value.mode);
  keys(value.controls, controls, "controls");
  for (const control of controls) gate(value.controls[control], value.mode, `controls.${control}`);
  return {
    fixtureId: value.fixtureId,
    mode: value.mode,
    status: "valid",
    liveVerification: "not-performed",
  };
}

export function parseRehearsal(textValue) {
  try {
    return JSON.parse(textValue);
  } catch {
    fail("packet", "invalid JSON (contents not echoed)");
  }
}

export async function runRehearsalCli(
  args,
  { stdout = console.log, stderr = console.error, read = readFile } = {}
) {
  try {
    let input;
    if (args.length === 1 && args[0] === "--fixture") {
      input = await read(fixtureUrl, "utf8");
    } else if (args.length === 2 && args[0] === "--verify" && !args[1].startsWith("--")) {
      try {
        input = await read(args[1], "utf8");
      } catch {
        fail("input", "could not read file");
      }
    } else {
      fail("usage", "node www/scripts/booking-rehearsal.mjs --fixture | --verify <path>");
    }
    const result = validateRehearsal(parseRehearsal(input));
    stdout(JSON.stringify(result));
    return 0;
  } catch (error) {
    stderr(error.message);
    return 1;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  process.exitCode = await runRehearsalCli(process.argv.slice(2));
}

export const fixturePath = fileURLToPath(fixtureUrl);
