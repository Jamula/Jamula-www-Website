import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { existsSync } from "node:fs";
import { createServer } from "node:http";
import { connect as connectSocket } from "node:net";
import { isDeepStrictEqual } from "node:util";
import { chromium } from "playwright";

const ACKNOWLEDGEMENT = "JAMULA_LIVE_ANALYTICS_ACK";
const CONSENT_KEY = "jamula.analytics-consent";
const GOOGLE_TAG_HOST = "www.googletagmanager.com";
const GOOGLE_COLLECTION_HOSTS = new Set([
  "www.google-analytics.com",
  "region1.google-analytics.com",
]);
const ORIGINS = new Map([
  ["https://jamula.net", "G-7JW27J2XSW"],
  ["https://www.jamula.net", "G-7JW27J2XSW"],
  ["https://jamula.com", "G-90MTZQ2EXX"],
  ["https://www.jamula.com", "G-90MTZQ2EXX"],
]);
const SENSITIVE_QUERY = "private=jamula-test%40example.invalid";
const SENSITIVE_FRAGMENT = "jamula-fragment-secret";
const RELEASE_FIELDS = {
  version: [/^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/, "X.Y.Z without a v prefix"],
  revision: [/^[a-f0-9]{40}$/, "a full lowercase Git SHA"],
  run: [/^[1-9]\d*$/, "a positive decimal workflow run ID"],
  attempt: [/^[1-9]\d*$/, "a positive decimal workflow run attempt"],
};
const APPROVED_HOSTS = new Set([...ORIGINS.keys()].map((origin) => new URL(origin).hostname));
const PROXY_PROBE_AUTHORITY = "jamula-live-probe.invalid:443";

let browser;
let allowlistProxy;

function executablePath() {
  if (process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH) {
    return process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH;
  }
  const bundledChromium = chromium.executablePath();
  if (existsSync(bundledChromium)) return bundledChromium;
  if (process.platform !== "win32") return undefined;
  const edge = "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
  return existsSync(edge) ? edge : undefined;
}

async function startAllowlistProxy() {
  const blockedAuthorities = [];
  const sockets = new Set();
  const server = createServer((request, response) => {
    blockedAuthorities.push(request.url);
    response.writeHead(403, { connection: "close" }).end("Direct HTTP is blocked.");
  });
  server.on("connect", (request, clientSocket, head) => {
    clientSocket.once("error", () => clientSocket.destroy());
    const [hostname, port] = request.url.split(":");
    if (!APPROVED_HOSTS.has(hostname) || port !== "443") {
      blockedAuthorities.push(request.url);
      clientSocket.end("HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n");
      return;
    }

    const upstream = connectSocket({ host: hostname, port: Number(port) });
    sockets.add(clientSocket);
    sockets.add(upstream);
    const close = () => {
      if (!clientSocket.destroyed) clientSocket.destroy();
      if (!upstream.destroyed) upstream.destroy();
      sockets.delete(clientSocket);
      sockets.delete(upstream);
    };
    clientSocket.once("close", close);
    upstream.once("close", close);
    clientSocket.once("error", close);
    upstream.once("error", close);
    upstream.once("connect", () => {
      clientSocket.write("HTTP/1.1 200 Connection Established\r\n\r\n");
      if (head.length > 0) upstream.write(head);
      clientSocket.pipe(upstream);
      upstream.pipe(clientSocket);
    });
  });

  await new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(0, "127.0.0.1", resolve);
  });

  return {
    blockedAuthorities,
    origin: `http://127.0.0.1:${server.address().port}`,
    async close() {
      for (const socket of sockets) socket.destroy();
      await new Promise((resolve) => server.close(() => resolve()));
    },
  };
}

async function verifyProxyRejectsNonAllowlistedHost(proxy) {
  const authority = PROXY_PROBE_AUTHORITY;
  const response = await new Promise((resolve, reject) => {
    const socket = connectSocket(new URL(proxy.origin).port, "127.0.0.1");
    let data = "";
    socket.setTimeout(5000, () => {
      socket.destroy();
      reject(new Error("Outbound allowlist proxy probe timed out."));
    });
    socket.once("error", reject);
    socket.on("data", (chunk) => {
      data += chunk.toString("utf8");
      if (data.includes("\r\n\r\n")) {
        socket.destroy();
        resolve(data);
      }
    });
    socket.once("connect", () => {
      socket.write(
        `CONNECT ${authority} HTTP/1.1\r\nHost: ${authority}\r\nProxy-Connection: close\r\n\r\n`
      );
    });
  });
  assert.match(response, /^HTTP\/1\.1 403 Forbidden/);
  assert.deepEqual(proxy.blockedAuthorities, [authority]);
}

async function verifyReleaseOrigin(origin, expected, fetchRelease) {
  const url = new URL(`${origin}/release.json`);
  url.searchParams.set("run", `${expected.run}-${expected.attempt}`);
  url.searchParams.set("check", randomUUID());
  const response = await fetchRelease(url, {
    cache: "no-store",
    headers: { accept: "application/json", "Cache-Control": "no-cache" },
    redirect: "error",
    signal: AbortSignal.timeout(15000),
  });
  assert.equal(response.status, 200, `HTTP ${response.status}`);
  if (!isDeepStrictEqual(await response.json(), expected)) {
    throw new Error(
      "metadata does not exactly match the approved version, revision, run and attempt"
    );
  }
}

export async function preflightRelease(env, fetchRelease = fetch) {
  if (env[ACKNOWLEDGEMENT] !== "1") {
    throw new Error(
      `Set ${ACKNOWLEDGEMENT}=1 only for an operator-approved live check of all four Jamula origins.`
    );
  }
  if (env.JAMULA_LIVE_ANALYTICS_ORIGIN) {
    throw new Error("Unset JAMULA_LIVE_ANALYTICS_ORIGIN; the verifier requires all four origins.");
  }
  const expected = Object.fromEntries(
    Object.entries(RELEASE_FIELDS).map(([field, [pattern, format]]) => {
      const name = `JAMULA_LIVE_ANALYTICS_${field.toUpperCase()}`;
      const value = env[name];
      if (typeof value !== "string" || value.trim() !== value || !pattern.test(value)) {
        throw new Error(`Set ${name} to ${format} from approved release evidence.`);
      }
      return [field, value];
    })
  );

  for (const origin of ORIGINS.keys()) {
    try {
      await verifyReleaseOrigin(origin, expected, fetchRelease);
    } catch (error) {
      throw new Error(`Release preflight failed for ${origin}/release.json`, { cause: error });
    }
  }
  return expected;
}

export async function verifyOriginScenarios(origin, identity, scenarios, fetchRelease = fetch) {
  try {
    await verifyReleaseOrigin(origin, identity, fetchRelease);
  } catch (error) {
    throw new Error(`Release identity revalidation failed before scenarios for ${origin}`, {
      cause: error,
    });
  }

  const failures = [];
  try {
    await scenarios();
  } catch (error) {
    failures.push(error);
  }

  try {
    await verifyReleaseOrigin(origin, identity, fetchRelease);
  } catch (error) {
    failures.push(
      new Error(`Release identity revalidation failed after scenarios for ${origin}`, {
        cause: error,
      })
    );
  }
  if (failures.length > 1) {
    throw new AggregateError(
      failures,
      `Scenarios and release identity revalidation failed for ${origin}`
    );
  }
  if (failures.length === 1) throw failures[0];
}

function collectionSummary(request) {
  const url = new URL(request.url());
  const parameters = new URLSearchParams(url.search);
  for (const entry of new URLSearchParams(request.postData() ?? "").entries()) {
    parameters.set(...entry);
  }
  const values = [...parameters.values()].join("\n");
  return {
    host: url.hostname,
    path: url.pathname,
    method: request.method(),
    measurementId: parameters.get("tid"),
    eventName: parameters.get("en"),
    pageLocation: parameters.get("dl"),
    pageTitle: parameters.get("dt"),
    pageReferrer: parameters.get("dr"),
    releaseVersion: parameters.get("ep.release_version"),
    sensitiveMarkerPresent:
      /jamula-test|example\.invalid|jamula-fragment-secret|mailto:|spam@/i.test(values),
  };
}

function assertMinimizedQueue(
  snapshot,
  origin,
  measurementId,
  releaseVersion,
  safePath,
  pageTitle,
  { contact = "forbidden" } = {}
) {
  const [consent, init, config, ...events] = snapshot.commands;
  assert.deepEqual(consent, [
    "consent",
    "default",
    {
      analytics_storage: "granted",
      ad_storage: "denied",
      ad_user_data: "denied",
      ad_personalization: "denied",
    },
  ]);
  assert.deepEqual(config, [
    "config",
    measurementId,
    {
      send_page_view: false,
      allow_google_signals: false,
      allow_ad_personalization_signals: false,
      page_location: `${origin}${safePath}`,
      page_title: pageTitle,
      page_referrer: "",
      ignore_referrer: true,
      cookie_prefix: "jamula",
      cookie_domain: "none",
      cookie_path: "/",
      cookie_expires: 0,
      cookie_update: false,
      cookie_flags: "Secure;SameSite=Lax",
      linker: { domains: [], accept_incoming: false, decorate_forms: false },
    },
  ]);
  assert.equal(init?.[0], "js");
  assert.equal(init?.length, 2);
  assert.ok(!Number.isNaN(Date.parse(init?.[1])));

  const pageView = [
    "event",
    "page_view",
    { send_to: measurementId, release_version: releaseVersion },
  ];
  const contactClick = [
    "event",
    "contact_click",
    {
      send_to: measurementId,
      release_version: releaseVersion,
      contact_method: "email",
    },
  ];
  const expectedEvents =
    contact === "required" ? [pageView, contactClick] : contact === "optional" ? null : [pageView];
  if (expectedEvents) {
    assert.deepEqual(events, expectedEvents);
  } else if (
    events.length === 2 &&
    JSON.stringify(events) === JSON.stringify([pageView, contactClick])
  ) {
    assert.deepEqual(events, [pageView, contactClick]);
  } else {
    assert.deepEqual(events, [pageView]);
  }
}

function assertNoUnexpectedTraffic(traffic) {
  assert.deepEqual(traffic.unexpectedExternal, []);
}

async function createScenario(
  origin,
  { gpc = false, blockedStorage = false, blockTag = false, unmodifiableWithdrawal = false } = {}
) {
  const context = await browser.newContext({
    serviceWorkers: "block",
    viewport: { width: 1365, height: 768 },
  });
  if (gpc) {
    await context.addInitScript(() => {
      Object.defineProperty(Navigator.prototype, "globalPrivacyControl", {
        configurable: true,
        get: () => true,
      });
    });
    await context.addInitScript(
      ({ key, host }) => {
        localStorage.setItem(
          key,
          JSON.stringify({
            version: 1,
            purpose: "pageviews-contact-intent",
            host,
            granted: true,
            time: Date.now(),
          })
        );
      },
      { key: CONSENT_KEY, host: new URL(origin).hostname }
    );
  }
  if (blockedStorage) {
    await context.addInitScript(() => {
      Object.defineProperty(window, "localStorage", {
        configurable: true,
        get() {
          throw new DOMException("Blocked for verification", "SecurityError");
        },
      });
    });
  }
  if (unmodifiableWithdrawal) {
    await context.addInitScript(
      ({ key, host }) => {
        localStorage.setItem(
          key,
          JSON.stringify({
            version: 1,
            purpose: "pageviews-contact-intent",
            host,
            granted: true,
            time: Date.now(),
          })
        );
        Object.defineProperty(Storage.prototype, "setItem", {
          configurable: true,
          value() {
            throw new DOMException("Blocked for verification", "SecurityError");
          },
        });
        Object.defineProperty(Storage.prototype, "removeItem", {
          configurable: true,
          value() {
            throw new DOMException("Blocked for verification", "SecurityError");
          },
        });
      },
      { key: CONSENT_KEY, host: new URL(origin).hostname }
    );
  }

  const traffic = {
    tagRequests: [],
    collections: [],
    unexpectedExternal: [],
  };
  await context.route("**/*", interceptTraffic(origin, traffic, blockTag));

  return { context, traffic };
}

export function interceptTraffic(origin, traffic, blockTag = false) {
  return async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.origin === origin) {
      await route.continue();
      return;
    }
    if (url.hostname === GOOGLE_TAG_HOST) {
      traffic.tagRequests.push(url.href);
      if (blockTag) await route.abort("blockedbyclient");
      else {
        await route.fulfill({
          status: 200,
          contentType: "application/javascript",
          body: "/* Jamula live-verification stub; no Google code is executed. */",
        });
      }
      return;
    }
    if (GOOGLE_COLLECTION_HOSTS.has(url.hostname)) {
      traffic.collections.push(collectionSummary(request));
      await route.abort("blockedbyclient");
      return;
    }
    traffic.unexpectedExternal.push(url.href);
    await route.abort("blockedbyclient");
  };
}

async function openPage(context, origin, path = `/?${SENSITIVE_QUERY}#${SENSITIVE_FRAGMENT}`) {
  const page = await context.newPage();
  await page.goto(`${origin}${path}`, { waitUntil: "domcontentloaded" });
  await page.waitForFunction(() => {
    const status = document.querySelector("#analytics-status");
    return status && status.textContent.length > 0;
  });
  return page;
}

async function state(page, measurementId, includeStorage = true) {
  return page.evaluate(
    ({ key, id, readStorage }) => {
      const commands = (window.dataLayer ?? []).map((entry) =>
        typeof entry?.[Symbol.iterator] === "function" ? [...entry] : entry
      );
      const consent = document.querySelector("#analytics-consent");
      const status = document.querySelector("#analytics-status");
      let receipt = null;
      let storageError = null;
      if (readStorage) {
        try {
          const raw = localStorage.getItem(key);
          receipt = raw ? JSON.parse(raw) : null;
        } catch (error) {
          storageError = String(error);
        }
      }
      return {
        activeElement: document.activeElement?.id ?? null,
        acceptDisabled: document.querySelector("#analytics-accept").disabled,
        commands,
        cookieNames: document.cookie
          .split(";")
          .map((item) => item.trim().split("=")[0])
          .filter(Boolean),
        gaDisabled: window[`ga-disable-${id}`],
        panelHidden: consent.hidden,
        preferencesHidden: document.querySelector("#analytics-preferences").hidden,
        receipt,
        releaseVersion: consent.dataset.releaseVersion,
        status: status.textContent,
        statusAriaLive: status.getAttribute("aria-live"),
        statusRole: status.getAttribute("role"),
        storageError,
        tagSources: [...document.querySelectorAll("script[src]")].map((script) => script.src),
        viewport: {
          clientWidth: document.documentElement.clientWidth,
          scrollWidth: document.documentElement.scrollWidth,
        },
        withdrawHidden: document.querySelector("#analytics-withdraw").hidden,
      };
    },
    { key: CONSENT_KEY, id: measurementId, readStorage: includeStorage }
  );
}

async function clickContact(page) {
  await page.evaluate(() => {
    const contact = document.querySelector("a[data-analytics-contact]");
    contact.addEventListener("click", (event) => event.preventDefault(), { once: true });
    contact.click();
  });
}

async function navigateSameOrigin(page, path) {
  await Promise.all([
    page.waitForNavigation({ waitUntil: "domcontentloaded" }),
    page.evaluate((target) => {
      const anchor = document.createElement("a");
      anchor.href = target;
      document.body.append(anchor);
      anchor.click();
    }, path),
  ]);
}

async function waitForTagRequests(traffic, count) {
  const deadline = Date.now() + 5000;
  while (traffic.tagRequests.length < count && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 20));
  }
  assert.ok(traffic.tagRequests.length >= count, "Expected Google tag request was not attempted.");
}

async function verifyDefaultOffAndControls(origin, measurementId, releaseVersion) {
  const { context, traffic } = await createScenario(origin);
  try {
    const page = await openPage(context, origin);
    const initial = await state(page, measurementId);
    assert.equal(initial.releaseVersion, releaseVersion);
    assert.equal(initial.panelHidden, false);
    assert.equal(initial.receipt, null);
    assert.equal(initial.gaDisabled, true);
    assert.deepEqual(
      initial.tagSources.filter((src) => new URL(src).hostname === GOOGLE_TAG_HOST),
      []
    );
    assert.deepEqual(initial.commands, []);
    assert.deepEqual(initial.cookieNames, []);
    assert.deepEqual(traffic.tagRequests, []);
    assert.deepEqual(traffic.collections, []);

    await page.locator("#analytics-reject").focus();
    await page.keyboard.press("Enter");
    const rejected = await state(page, measurementId);
    assert.deepEqual(
      rejected.receipt && {
        granted: rejected.receipt.granted,
        host: rejected.receipt.host,
        purpose: rejected.receipt.purpose,
        version: rejected.receipt.version,
      },
      {
        granted: false,
        host: new URL(origin).hostname,
        purpose: "pageviews-contact-intent",
        version: 1,
      }
    );
    assert.equal(rejected.panelHidden, true);
    assert.equal(rejected.activeElement, "analytics-preferences");
    assert.deepEqual(rejected.commands, []);
    assert.deepEqual(traffic.tagRequests, []);
    assert.deepEqual(traffic.collections, []);
    assert.equal(rejected.statusRole, "status");
    assert.equal(rejected.statusAriaLive, "polite");

    await page.locator("#analytics-preferences").focus();
    await page.keyboard.press("Enter");
    assert.equal((await state(page, measurementId)).activeElement, "analytics-accept");
    await page.keyboard.press("Tab");
    assert.equal((await state(page, measurementId)).activeElement, "analytics-reject");
    await page.keyboard.press("Enter");

    await page.locator("#analytics-preferences").focus();
    await page.keyboard.press("Enter");
    await page.setViewportSize({ width: 683, height: 384 });
    const narrow = await state(page, measurementId);
    assert.equal(narrow.panelHidden, false);
    assert.ok(
      narrow.viewport.scrollWidth <= narrow.viewport.clientWidth + 1,
      `200%-equivalent layout overflowed at ${origin}: ${JSON.stringify(narrow.viewport)}`
    );
    assert.equal(narrow.activeElement, "analytics-accept");
    assertNoUnexpectedTraffic(traffic);
  } finally {
    context.close().catch(() => {});
  }
}

async function verifyOptInMinimizationWithdrawalAndHistory(origin, measurementId, releaseVersion) {
  const { context, traffic } = await createScenario(origin);
  try {
    const page = await openPage(context, origin);
    await page.locator("#analytics-accept").focus();
    await page.keyboard.press("Enter");
    await waitForTagRequests(traffic, 1);

    const active = await state(page, measurementId);
    assert.equal(active.receipt.granted, true);
    assert.equal(active.receipt.host, new URL(origin).hostname);
    assert.equal(active.gaDisabled, false);
    assert.equal(active.panelHidden, true);
    assert.equal(active.releaseVersion, releaseVersion);
    assert.deepEqual(traffic.tagRequests, [
      `https://www.googletagmanager.com/gtag/js?id=${measurementId}`,
    ]);
    assert.equal(
      active.tagSources
        .filter((src) => src.startsWith("https://"))
        .filter((src) => src.includes(measurementId)).length,
      1
    );
    assertMinimizedQueue(active, origin, measurementId, releaseVersion, "/", "Jamula home");

    await clickContact(page);
    const optedIn = await state(page, measurementId);
    assertMinimizedQueue(optedIn, origin, measurementId, releaseVersion, "/", "Jamula home", {
      contact: "required",
    });
    assert.doesNotMatch(
      JSON.stringify(optedIn.commands),
      /jamula-test|example\.invalid|jamula-fragment-secret|mailto:|spam@|user_id/
    );
    assert.deepEqual(traffic.collections, []);

    await navigateSameOrigin(page, `/privacy/?${SENSITIVE_QUERY}#${SENSITIVE_FRAGMENT}`);
    await waitForTagRequests(traffic, 2);
    let historyState = await state(page, measurementId);
    assert.match(
      await page.evaluate(() => document.referrer),
      /private=jamula-test%40example\.invalid/
    );
    assertMinimizedQueue(
      historyState,
      origin,
      measurementId,
      releaseVersion,
      "/privacy/",
      "Website analytics privacy"
    );

    await page.goBack({ waitUntil: "domcontentloaded" });
    historyState = await state(page, measurementId);
    assertMinimizedQueue(historyState, origin, measurementId, releaseVersion, "/", "Jamula home", {
      contact: "optional",
    });

    await page.goForward({ waitUntil: "domcontentloaded" });
    historyState = await state(page, measurementId);
    assertMinimizedQueue(
      historyState,
      origin,
      measurementId,
      releaseVersion,
      "/privacy/",
      "Website analytics privacy"
    );

    let requestsBeforeNavigation = traffic.tagRequests.length;
    await navigateSameOrigin(page, "/tech/evidence-gated-static-delivery/");
    await waitForTagRequests(traffic, requestsBeforeNavigation + 1);
    historyState = await state(page, measurementId);
    assertMinimizedQueue(
      historyState,
      origin,
      measurementId,
      releaseVersion,
      "/tech/",
      "Technical note"
    );

    requestsBeforeNavigation = traffic.tagRequests.length;
    await navigateSameOrigin(
      page,
      `/private-jamula-test@example.invalid?${SENSITIVE_QUERY}#${SENSITIVE_FRAGMENT}`
    );
    await waitForTagRequests(traffic, requestsBeforeNavigation + 1);
    historyState = await state(page, measurementId);
    assertMinimizedQueue(
      historyState,
      origin,
      measurementId,
      releaseVersion,
      "/404",
      "Page not found"
    );
    assert.doesNotMatch(
      JSON.stringify(historyState.commands),
      /private-jamula-test|example\.invalid|jamula-fragment-secret/
    );

    await page.close();
    const requestsBeforeRevisit = traffic.tagRequests.length;
    const revisited = await openPage(context, origin);
    await waitForTagRequests(traffic, requestsBeforeRevisit + 1);
    const revisitState = await state(revisited, measurementId);
    assert.equal(revisitState.panelHidden, true);
    assert.equal(revisitState.receipt.granted, true);
    assertMinimizedQueue(revisitState, origin, measurementId, releaseVersion, "/", "Jamula home");

    await revisited.evaluate(
      ({ id }) => {
        document.cookie = "jamula_ga=owned; Max-Age=60; Path=/; Secure; SameSite=Lax";
        document.cookie = `jamula_ga_${id.slice(2)}=owned; Max-Age=60; Path=/; Secure; SameSite=Lax`;
        document.cookie = "unrelated=preserved; Max-Age=60; Path=/; Secure; SameSite=Lax";
      },
      { id: measurementId }
    );
    assert.deepEqual(traffic.collections, []);
    assertNoUnexpectedTraffic(traffic);
    const requestsBeforeWithdrawal = traffic.tagRequests.length + traffic.collections.length;
    await revisited.locator("#analytics-preferences").focus();
    await revisited.keyboard.press("Tab");
    assert.equal((await state(revisited, measurementId)).activeElement, "analytics-withdraw");
    await Promise.all([
      revisited.waitForNavigation({ waitUntil: "domcontentloaded" }),
      revisited.keyboard.press("Enter"),
    ]);
    await revisited.waitForFunction(() => document.querySelector("#analytics-status")?.textContent);
    const withdrawn = await state(revisited, measurementId);
    assert.equal(withdrawn.receipt.granted, false);
    assert.equal(withdrawn.gaDisabled, true);
    assert.equal(withdrawn.panelHidden, true);
    assert.deepEqual(withdrawn.commands, []);
    assert.ok(!withdrawn.cookieNames.includes("jamula_ga"));
    assert.ok(!withdrawn.cookieNames.includes(`jamula_ga_${measurementId.slice(2)}`));
    assert.ok(withdrawn.cookieNames.includes("unrelated"));
    await clickContact(revisited);
    await new Promise((resolve) => setTimeout(resolve, 100));
    assert.deepEqual((await state(revisited, measurementId)).commands, []);
    assert.equal(
      traffic.tagRequests.length + traffic.collections.length,
      requestsBeforeWithdrawal,
      "Withdrawal must not add Google tag or collection requests."
    );
    assert.deepEqual(traffic.collections, []);
    assertNoUnexpectedTraffic(traffic);
  } finally {
    context.close().catch(() => {});
  }
}

async function verifyGpcAndFailureModes(origin, measurementId) {
  {
    const { context, traffic } = await createScenario(origin, { gpc: true });
    try {
      const page = await openPage(context, origin);
      await page.locator("#analytics-accept").isDisabled();
      const gpc = await state(page, measurementId);
      assert.equal(gpc.receipt.granted, true);
      assert.equal(gpc.acceptDisabled, true);
      assert.equal(gpc.gaDisabled, true);
      assert.deepEqual(gpc.commands, []);
      assert.match(gpc.status, /Global Privacy Control/);
      assert.deepEqual(traffic.tagRequests, []);
      assert.deepEqual(traffic.collections, []);
      assertNoUnexpectedTraffic(traffic);
    } finally {
      context.close().catch(() => {});
    }
  }

  {
    const { context, traffic } = await createScenario(origin, { blockedStorage: true });
    try {
      const page = await openPage(context, origin);
      await page.locator("#analytics-accept").focus();
      await page.keyboard.press("Enter");
      const blocked = await state(page, measurementId, false);
      assert.equal(blocked.gaDisabled, true);
      assert.deepEqual(blocked.commands, []);
      assert.match(
        blocked.status,
        /Your choice could not be saved; clear site data before returning\./
      );
      assert.deepEqual(traffic.tagRequests, []);
      assert.deepEqual(traffic.collections, []);
      assertNoUnexpectedTraffic(traffic);
    } finally {
      context.close().catch(() => {});
    }
  }

  {
    const { context, traffic } = await createScenario(origin, {
      unmodifiableWithdrawal: true,
    });
    try {
      const page = await openPage(context, origin);
      await waitForTagRequests(traffic, 1);
      await page.locator("#analytics-withdraw").click();
      const blocked = await state(page, measurementId);
      assert.equal(blocked.receipt.granted, true);
      assert.equal(blocked.gaDisabled, true);
      assert.equal(blocked.panelHidden, false);
      assert.deepEqual(blocked.commands, []);
      assert.equal(
        blocked.status,
        "Analytics is off on this page only. Your withdrawal could not be saved, so analytics may resume on a later page load. Clear site data in your browser before reloading or returning."
      );
      assert.deepEqual(
        blocked.tagSources.filter((src) => new URL(src).hostname === GOOGLE_TAG_HOST),
        []
      );
      assert.deepEqual(traffic.collections, []);
      assertNoUnexpectedTraffic(traffic);
    } finally {
      context.close().catch(() => {});
    }
  }

  {
    const { context, traffic } = await createScenario(origin, { blockTag: true });
    try {
      const page = await openPage(context, origin);
      await page.locator("#analytics-accept").focus();
      await page.keyboard.press("Enter");
      await page.waitForFunction(() =>
        document.querySelector("#analytics-status")?.textContent.includes("could not load")
      );
      await waitForTagRequests(traffic, 1);
      const failed = await state(page, measurementId);
      assert.equal(failed.gaDisabled, true);
      assert.deepEqual(failed.commands, []);
      assert.equal(failed.receipt.granted, true);
      assert.match(failed.status, /could not load.*choice remains saved/i);
      assert.deepEqual(traffic.collections, []);
      assertNoUnexpectedTraffic(traffic);
    } finally {
      context.close().catch(() => {});
    }
  }
}

async function verifyCrossTabWithdrawal(origin, measurementId) {
  const { context, traffic } = await createScenario(origin);
  try {
    const first = await openPage(context, origin);
    await first.locator("#analytics-accept").click();
    await waitForTagRequests(traffic, 1);

    const second = await openPage(context, origin, "/");
    await waitForTagRequests(traffic, 2);
    assert.equal((await state(second, measurementId)).gaDisabled, false);
    assert.deepEqual(traffic.collections, []);
    assertNoUnexpectedTraffic(traffic);
    const requestsBeforeWithdrawal = traffic.tagRequests.length + traffic.collections.length;

    await Promise.all([
      first.waitForNavigation({ waitUntil: "domcontentloaded" }),
      first.locator("#analytics-withdraw").click(),
    ]);
    await second.waitForFunction((id) => window[`ga-disable-${id}`] === true, measurementId);
    const stopped = await state(second, measurementId);
    assert.equal(stopped.receipt.granted, false);
    assert.equal(stopped.gaDisabled, true);
    assert.deepEqual(stopped.commands, []);
    await clickContact(second);
    await new Promise((resolve) => setTimeout(resolve, 100));
    assert.deepEqual((await state(second, measurementId)).commands, []);
    assert.equal(traffic.tagRequests.length + traffic.collections.length, requestsBeforeWithdrawal);
    assert.deepEqual(traffic.collections, []);
    assertNoUnexpectedTraffic(traffic);
  } finally {
    context.close().catch(() => {});
  }
}

async function main() {
  const identity = await preflightRelease(process.env);
  for (const origin of ORIGINS.keys()) {
    console.log(
      `ARTIFACT ${origin} ${identity.version} ${identity.revision} run=${identity.run} attempt=${identity.attempt}`
    );
  }
  allowlistProxy = await startAllowlistProxy();
  await verifyProxyRejectsNonAllowlistedHost(allowlistProxy);
  browser = await chromium.launch({
    executablePath: executablePath(),
    headless: true,
    args: [
      "--disable-background-networking",
      "--disable-component-update",
      "--disable-quic",
      "--disable-sync",
      `--proxy-server=${allowlistProxy.origin}`,
      "--proxy-bypass-list=<-loopback>",
      "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
    ],
  });
  console.log(`BROWSER Chromium ${browser.version()}`);

  for (const [origin, measurementId] of ORIGINS) {
    try {
      await verifyOriginScenarios(origin, identity, async () => {
        await verifyDefaultOffAndControls(origin, measurementId, identity.version);
        await verifyOptInMinimizationWithdrawalAndHistory(origin, measurementId, identity.version);
        await verifyGpcAndFailureModes(origin, measurementId);
        await verifyCrossTabWithdrawal(origin, measurementId);
      });
      console.log(`PASS ${origin}`);
    } catch (error) {
      console.error(`FAIL ${origin}\n${error?.stack ?? error}`);
      throw error;
    }
  }
  assert.deepEqual(allowlistProxy.blockedAuthorities, [PROXY_PROBE_AUTHORITY]);
  console.log(
    "PASS outbound allowlist: only the deliberate denial probe was blocked; Google traffic stayed local."
  );
}

if (import.meta.main) {
  let exitCode = 0;
  try {
    await main();
  } catch (error) {
    console.error(error);
    exitCode = 1;
  } finally {
    await Promise.race([
      browser?.close().catch(() => {}),
      new Promise((resolve) => setTimeout(resolve, 3000)),
    ]);
    await allowlistProxy?.close();
  }
  process.exit(exitCode);
}
