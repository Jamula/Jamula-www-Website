import assert from "node:assert/strict";
import { existsSync } from "node:fs";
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
const EXPECTED_RELEASE = "0.1.0";

let browser;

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

async function createScenario(
  origin,
  { gpc = false, blockedStorage = false, blockTag = false } = {}
) {
  assert.equal(
    process.env[ACKNOWLEDGEMENT],
    "1",
    `Set ${ACKNOWLEDGEMENT}=1 to run live verification.`
  );
  const context = await browser.newContext({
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

  const traffic = {
    tagRequests: [],
    collections: [],
    unexpectedExternal: [],
  };
  await context.route("**/*", async (route) => {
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
  });

  return { context, traffic };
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
      const commands = (window.dataLayer ?? [])
        .filter((entry) => typeof entry?.[Symbol.iterator] === "function")
        .map((entry) => [...entry]);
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

async function waitForTagRequests(traffic, count) {
  const deadline = Date.now() + 5000;
  while (traffic.tagRequests.length < count && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 20));
  }
  assert.ok(traffic.tagRequests.length >= count, "Expected Google tag request was not attempted.");
}

async function verifyDefaultOffAndControls(origin, measurementId) {
  const { context, traffic } = await createScenario(origin);
  try {
    const page = await openPage(context, origin);
    const initial = await state(page, measurementId);
    assert.equal(initial.releaseVersion, EXPECTED_RELEASE);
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
    assert.deepEqual(traffic.unexpectedExternal, []);
  } finally {
    context.close().catch(() => {});
  }
}

async function verifyOptInMinimizationWithdrawalAndHistory(origin, measurementId) {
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
    assert.equal(active.releaseVersion, EXPECTED_RELEASE);
    assert.deepEqual(traffic.tagRequests, [
      `https://www.googletagmanager.com/gtag/js?id=${measurementId}`,
    ]);
    assert.equal(
      active.tagSources
        .filter((src) => src.startsWith("https://"))
        .filter((src) => src.includes(measurementId)).length,
      1
    );
    const config = active.commands.find(([command]) => command === "config");
    assert.equal(config?.[1], measurementId);
    assert.deepEqual(config?.[2]?.linker, {
      domains: [],
      accept_incoming: false,
      decorate_forms: false,
    });
    assert.equal(config?.[2]?.page_location, `${origin}/`);
    assert.equal(config?.[2]?.page_referrer, "");
    assert.equal(config?.[2]?.ignore_referrer, true);
    assert.equal(config?.[2]?.allow_google_signals, false);
    assert.equal(config?.[2]?.allow_ad_personalization_signals, false);

    await clickContact(page);
    const optedIn = await state(page, measurementId);
    assert.equal(
      optedIn.commands.filter(([command, name]) => command === "event" && name === "page_view")
        .length,
      1
    );
    assert.equal(
      optedIn.commands.filter(([command, name]) => command === "event" && name === "contact_click")
        .length,
      1
    );
    assert.doesNotMatch(
      JSON.stringify(optedIn.commands),
      /jamula-test|example\.invalid|jamula-fragment-secret|mailto:|spam@|user_id/
    );
    assert.deepEqual(traffic.collections, []);

    await page.goto(`${origin}/privacy/?${SENSITIVE_QUERY}#${SENSITIVE_FRAGMENT}`, {
      waitUntil: "domcontentloaded",
    });
    await waitForTagRequests(traffic, 2);
    let historyState = await state(page, measurementId);
    assert.equal(
      historyState.commands.find(([command]) => command === "config")[2].page_location,
      `${origin}/privacy/`
    );
    assert.equal(
      historyState.commands.filter(([command, name]) => command === "event" && name === "page_view")
        .length,
      1
    );

    await page.goBack({ waitUntil: "domcontentloaded" });
    historyState = await state(page, measurementId);
    assert.equal(
      historyState.commands.find(([command]) => command === "config")[2].page_location,
      `${origin}/`
    );
    assert.equal(
      historyState.commands.filter(([command, name]) => command === "event" && name === "page_view")
        .length,
      1
    );

    await page.goForward({ waitUntil: "domcontentloaded" });
    historyState = await state(page, measurementId);
    assert.equal(
      historyState.commands.find(([command]) => command === "config")[2].page_location,
      `${origin}/privacy/`
    );
    assert.equal(
      historyState.commands.filter(([command, name]) => command === "event" && name === "page_view")
        .length,
      1
    );

    await page.close();
    const requestsBeforeRevisit = traffic.tagRequests.length;
    const revisited = await openPage(context, origin);
    await waitForTagRequests(traffic, requestsBeforeRevisit + 1);
    const revisitState = await state(revisited, measurementId);
    assert.equal(revisitState.panelHidden, true);
    assert.equal(revisitState.receipt.granted, true);
    assert.equal(
      revisitState.commands.filter(([command, name]) => command === "event" && name === "page_view")
        .length,
      1
    );

    await revisited.evaluate(
      ({ id }) => {
        document.cookie = "jamula_ga=owned; Max-Age=60; Path=/; Secure; SameSite=Lax";
        document.cookie = `jamula_ga_${id.slice(2)}=owned; Max-Age=60; Path=/; Secure; SameSite=Lax`;
        document.cookie = "unrelated=preserved; Max-Age=60; Path=/; Secure; SameSite=Lax";
      },
      { id: measurementId }
    );
    const requestsBeforeWithdrawal = traffic.tagRequests.length + traffic.collections.length;
    await revisited.locator("#analytics-withdraw").focus();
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
    assert.equal(
      traffic.tagRequests.length + traffic.collections.length,
      requestsBeforeWithdrawal,
      "Withdrawal must not add Google tag or collection requests."
    );
    assert.deepEqual(traffic.unexpectedExternal, []);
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
      assert.match(blocked.status, /off|could not be saved/i);
      assert.deepEqual(traffic.tagRequests, []);
      assert.deepEqual(traffic.collections, []);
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

    const second = await openPage(context, origin, "/privacy/");
    await waitForTagRequests(traffic, 2);
    assert.equal((await state(second, measurementId)).gaDisabled, false);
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
    await clickContact(first);
    await new Promise((resolve) => setTimeout(resolve, 100));
    assert.equal(traffic.tagRequests.length + traffic.collections.length, requestsBeforeWithdrawal);
  } finally {
    context.close().catch(() => {});
  }
}

async function main() {
  assert.equal(
    process.env[ACKNOWLEDGEMENT],
    "1",
    `This opt-in verifier contacts all four live Jamula origins. Set ${ACKNOWLEDGEMENT}=1 to acknowledge the bounded live test; Google tag and collection requests are intercepted locally by Playwright and no analytics traffic reaches Google.`
  );
  browser = await chromium.launch({
    executablePath: executablePath(),
    headless: true,
    args: ["--disable-background-networking", "--disable-component-update", "--disable-sync"],
  });

  const requestedOrigin = process.env.JAMULA_LIVE_ANALYTICS_ORIGIN;
  const selectedOrigins = requestedOrigin
    ? [...ORIGINS].filter(([origin]) => origin === requestedOrigin)
    : [...ORIGINS];
  assert.ok(
    selectedOrigins.length > 0,
    `Unknown ${requestedOrigin} requested by JAMULA_LIVE_ANALYTICS_ORIGIN.`
  );

  for (const [origin, measurementId] of selectedOrigins) {
    try {
      await verifyDefaultOffAndControls(origin, measurementId);
      await verifyOptInMinimizationWithdrawalAndHistory(origin, measurementId);
      await verifyGpcAndFailureModes(origin, measurementId);
      await verifyCrossTabWithdrawal(origin, measurementId);
      console.log(`PASS ${origin}`);
    } catch (error) {
      console.error(`FAIL ${origin}\n${error?.stack ?? error}`);
      throw error;
    }
  }
}

let exitCode = 0;
try {
  await main();
} catch (error) {
  console.error(error?.stack ?? error);
  exitCode = 1;
} finally {
  await Promise.race([
    browser?.close().catch(() => {}),
    new Promise((resolve) => setTimeout(resolve, 3000)),
  ]);
}

process.exit(exitCode);
