import assert from "node:assert/strict";
import { existsSync } from "node:fs";
import { resolve } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";
import { startDistServer } from "../scripts/verify-wcag-cls.mjs";
import { requireBrowserEgressIsolationAcknowledgement } from "./browser-egress-isolation.mjs";

const dist = fileURLToPath(new URL("../dist/", import.meta.url));
const email = "spam@jamula.net";
const inquiryName = "Contact Jamula, Inc.";
const edge = "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";

function executablePath() {
  if (process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH) {
    return process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH;
  }
  if (existsSync(chromium.executablePath())) return chromium.executablePath();
  if (process.platform === "win32" && existsSync(edge)) return edge;
  return undefined;
}

async function openPage(browser, origin, options, path = "/") {
  const context = await browser.newContext(options);
  const external = [];
  await context.route("**/*", (route) => {
    const url = new URL(route.request().url());
    if (url.origin === origin) return route.continue();
    external.push(url.href);
    return route.abort("blockedbyclient");
  });
  const page = await context.newPage();
  const response = await page.goto(`${origin}${path}`, { waitUntil: "load" });
  assert.equal(response.status(), 200);
  return { context, page, external };
}

async function visibleInquiry(page) {
  const inquiry = page.getByRole("main").getByRole("link", { name: inquiryName, exact: true });
  assert.equal(await inquiry.count(), 1);
  assert.equal(await inquiry.getAttribute("href"), `mailto:${email}`);
  assert.equal(await inquiry.isVisible(), true);
  const fallback = page.locator(".next__email");
  assert.equal(await fallback.textContent(), email);
  assert.equal(await fallback.isVisible(), true);
  assert.equal(
    (await fallback.locator("..").innerText()).replace(/\s+/g, " ").trim(),
    `If the email link does not open your mail app, copy this address: ${email}`
  );
  const offer = page.getByRole("heading", { level: 1 });
  assert.equal(await offer.count(), 1);
  assert.deepEqual(
    (await offer.innerText()).split(/\n/).map((line) => line.trim()),
    ["AI strategy.", "Custom software.", "Cloud consulting."]
  );
  assert.equal(await page.getByRole("main").count(), 1);
  assert.equal(await page.getByRole("navigation", { name: "Primary navigation" }).count(), 1);
  return inquiry;
}

async function navigationInquiry(page) {
  const navigation = page.getByRole("navigation", { name: "Primary navigation" });
  const link = navigation.getByRole("link", { name: inquiryName, exact: true });
  assert.equal(await link.count(), 1);
  assert.equal(await link.getAttribute("href"), "/#contact");
  assert.equal(await link.isVisible(), true);
  return link;
}

async function focusDetails(locator) {
  const read = () =>
    locator.evaluate((element) => {
      getComputedStyle(element);
      const rect = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      const outlineWidth = parseFloat(style.outlineWidth);
      const outlineOffset = parseFloat(style.outlineOffset);
      return {
        active: element === document.activeElement,
        focusVisible: element.matches(":focus-visible"),
        outline: style.outlineStyle,
        outlineWidth,
        outlineOffset,
        outlineExtent:
          style.outlineStyle === "none" ? 0 : Math.max(0, outlineWidth + outlineOffset),
        x: rect.x,
        right: rect.right,
        y: rect.y,
        bottom: rect.bottom,
        viewportWidth: document.documentElement.clientWidth,
        viewportHeight: window.innerHeight,
      };
    });
  const deadline = Date.now() + 3000;
  let focus = await read();
  while (Date.now() < deadline && !focusOutlineInsideViewport(focus)) {
    await new Promise((resolve) => setTimeout(resolve, 50));
    focus = await read();
  }
  return focus;
}

function focusOutlineInsideViewport(focus) {
  return (
    focus.x - focus.outlineExtent >= 0 &&
    focus.right + focus.outlineExtent <= focus.viewportWidth &&
    focus.y - focus.outlineExtent >= 0 &&
    focus.bottom + focus.outlineExtent <= focus.viewportHeight
  );
}

function assertVisibleFocus(focus) {
  assert.equal(focus.active, true);
  assert.equal(focus.focusVisible, true);
  assert.notEqual(focus.outline, "none");
  assert.ok(focus.outlineWidth >= 2, JSON.stringify(focus));
  assert.ok(focus.outlineOffset >= 0, JSON.stringify(focus));
  assert.ok(focus.outlineExtent >= focus.outlineWidth, JSON.stringify(focus));
  assert.ok(
    focusOutlineInsideViewport(focus),
    `focus outline is outside the viewport: ${JSON.stringify(focus)}`
  );
}

test("homepage offers and inquiry are reachable with keyboard, no JavaScript, and 320 CSS pixels", async (t) => {
  requireBrowserEgressIsolationAcknowledgement();
  const server = await startDistServer(resolve(dist));
  let browser;
  try {
    browser = await chromium.launch({
      headless: true,
      executablePath: executablePath(),
      args: [
        "--disable-background-networking",
        "--disable-component-update",
        "--disable-sync",
        "--disable-quic",
        "--proxy-server=127.0.0.1:9",
        "--proxy-bypass-list=127.0.0.1",
        "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
      ],
    });
    t.diagnostic(`Chromium ${browser.version()}; loopback-only fixture; no mail sent`);
    for (const viewport of [
      { width: 1280, height: 720 },
      { width: 320, height: 640 },
    ]) {
      await t.test(`${viewport.width} CSS pixels: keyboard from initial focus`, async () => {
        const { context, page, external } = await openPage(browser, server.origin, {
          viewport,
          javaScriptEnabled: true,
          reducedMotion: "reduce",
        });
        try {
          const inquiry = await visibleInquiry(page);
          await page.keyboard.press("Tab");
          const skip = page.getByRole("link", { name: "Skip to main content" });
          assertVisibleFocus(await focusDetails(skip));
          await page.keyboard.press("Enter");
          assert.equal(await page.evaluate(() => document.activeElement.id), "main-content");
          await page.goto(`${server.origin}/`, { waitUntil: "load" });
          await page.keyboard.press("Tab");
          assertVisibleFocus(await focusDetails(skip));
          const tabStops = ["Skip to main content"];
          for (let index = 0; index < 15; index++) {
            await page.keyboard.press("Tab");
            const name = await page.evaluate(() => document.activeElement.textContent.trim());
            tabStops.push(name);
            if (await inquiry.evaluate((element) => element === document.activeElement)) break;
          }
          assert.deepEqual(tabStops, [
            "Skip to main content",
            "Jamula",
            inquiryName,
            "The engagement",
            "Services",
            "Approach",
            "About",
            "Tech",
            "Re-read how the three disciplines combine",
            inquiryName,
          ]);
          assertVisibleFocus(await focusDetails(inquiry));
          const activated = [];
          await page.exposeFunction("recordInquiryActivation", (href) => activated.push(href));
          await inquiry.evaluate((element) => {
            element.addEventListener("click", (event) => {
              event.preventDefault();
              window.recordInquiryActivation(element.href);
            });
          });
          await page.keyboard.press("Enter");
          assert.deepEqual(activated, [`mailto:${email}`]);
          assert.deepEqual(external, []);
        } finally {
          await context.close();
        }
      });

      await t.test(`${viewport.width} CSS pixels: no-JavaScript fallback and reflow`, async () => {
        const { context, page, external } = await openPage(browser, server.origin, {
          viewport,
          javaScriptEnabled: false,
        });
        try {
          const inquiry = await visibleInquiry(page);
          const noScript = page.locator("noscript p");
          assert.equal(
            await noScript.textContent(),
            "Optional analytics is off because JavaScript is disabled."
          );
          assert.equal(await noScript.isVisible(), true);
          assert.equal(await page.locator("#analytics-consent").isVisible(), false);
          assert.equal(await page.locator("#analytics-preferences").isVisible(), false);
          assert.equal(
            await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
            true
          );
          await page.keyboard.press("Tab");
          assertVisibleFocus(
            await focusDetails(page.getByRole("link", { name: "Skip to main content" }))
          );
          await page.keyboard.press("Enter");
          assert.equal(await page.evaluate(() => document.activeElement.id), "main-content");
          await page.goto(`${server.origin}/`, { waitUntil: "load" });
          await page.keyboard.press("Tab");
          for (let index = 0; index < 15; index++) {
            await page.keyboard.press("Tab");
            if (await inquiry.evaluate((element) => element === document.activeElement)) break;
          }
          assertVisibleFocus(await focusDetails(inquiry));
          assert.equal(
            await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth),
            true
          );
          assert.deepEqual(external, []);
        } finally {
          await context.close();
        }
      });

      await t.test(
        `${viewport.width} CSS pixels: primary contact shortcut with and without JavaScript`,
        async () => {
          for (const javaScriptEnabled of [true, false]) {
            const { context, page, external } = await openPage(browser, server.origin, {
              viewport,
              javaScriptEnabled,
              reducedMotion: "reduce",
            });
            try {
              const shortcut = await navigationInquiry(page);
              const inquiry = await visibleInquiry(page);
              await page.keyboard.press("Tab");
              await page.keyboard.press("Tab");
              await page.keyboard.press("Tab");
              assertVisibleFocus(await focusDetails(shortcut));
              await page.keyboard.press("Enter");
              await page.waitForURL(`${server.origin}/#contact`);
              await page.waitForFunction(() => document.activeElement.id === "contact");
              const focus = await focusDetails(inquiry);
              assertVisibleFocus(focus);
              assert.equal(focus.outlineExtent, focus.outlineWidth + focus.outlineOffset);
              assert.throws(
                () => assertVisibleFocus({ ...focus, y: 0 }),
                /focus outline is outside the viewport/
              );
              assert.throws(
                () => assertVisibleFocus({ ...focus, x: 0 }),
                /focus outline is outside the viewport/
              );
              const fallback = await page.locator(".next__email").boundingBox();
              assert.ok(fallback?.y >= 0 && fallback.y + fallback.height <= viewport.height);
              assert.equal(
                await page.evaluate(
                  () => document.documentElement.scrollWidth <= window.innerWidth
                ),
                true
              );
              if (javaScriptEnabled) {
                const activated = [];
                await page.exposeFunction("recordInquiryActivation", (href) =>
                  activated.push(href)
                );
                await inquiry.evaluate((element) => {
                  element.addEventListener("click", (event) => {
                    event.preventDefault();
                    window.recordInquiryActivation(element.href);
                  });
                });
                await page.keyboard.press("Enter");
                assert.deepEqual(activated, [`mailto:${email}`]);
              }
              assert.deepEqual(external, []);
              // Start without an earlier /#contact entry that could restore focus from history.
              const crossDocument = await openPage(
                browser,
                server.origin,
                { viewport, javaScriptEnabled, reducedMotion: "reduce" },
                "/tech/"
              );
              try {
                await (await navigationInquiry(crossDocument.page)).click();
                await crossDocument.page.waitForURL(`${server.origin}/#contact`);
                await crossDocument.page.waitForLoadState("load");
                await crossDocument.page.waitForFunction(
                  () => document.activeElement.id === "contact"
                );
                assertVisibleFocus(await focusDetails(await visibleInquiry(crossDocument.page)));
                assert.deepEqual(crossDocument.external, []);
              } finally {
                await crossDocument.context.close();
              }
            } finally {
              await context.close();
            }
          }
        }
      );
    }
  } finally {
    await browser?.close();
    await server.close();
  }
});
