// Local diagnostic only: no field vitals, throttling, or interaction measurement.
import { spawn } from "node:child_process";
import { createServer } from "node:http";
import { mkdtemp, readdir, readFile, rm } from "node:fs/promises";
import { createRequire } from "node:module";
import {
  dirname,
  extname,
  isAbsolute,
  join,
  relative as relativePath,
  resolve,
  sep,
} from "node:path";
import { pathToFileURL } from "node:url";
import { parse as parseHtml } from "parse5";

const requireFromWww = createRequire(new URL("../package.json", import.meta.url));
const { SaxesParser } = requireFromWww("saxes");

const DEFAULT_BROWSER_EXIT_TIMEOUT_MS = 5000;

export function listenMeasurementServer(server, port = 0) {
  return new Promise((resolveListen, rejectListen) => {
    let completed = false;
    const finish = (error) => {
      if (completed) return;
      completed = true;
      server.removeListener("error", onError);
      server.removeListener("listening", onListening);
      error ? rejectListen(error) : resolveListen();
    };
    const onError = (error) => finish(error);
    const onListening = () => finish();

    server.once("error", onError);
    server.once("listening", onListening);
    try {
      server.listen(port, "127.0.0.1");
    } catch (error) {
      finish(error);
    }
  });
}

function browserHasExited(browser) {
  return (
    (browser.exitCode !== null && browser.exitCode !== undefined) ||
    (browser.signalCode !== null && browser.signalCode !== undefined)
  );
}

export function waitForBrowserExit(
  browser,
  timeoutMs = DEFAULT_BROWSER_EXIT_TIMEOUT_MS,
  { scheduleTimeout = setTimeout, cancelTimeout = clearTimeout } = {}
) {
  if (browserHasExited(browser)) return Promise.resolve(true);

  return new Promise((resolveExit, rejectExit) => {
    let timer;
    const finish = (error) => {
      browser.removeListener("exit", onExit);
      if (timer !== undefined) cancelTimeout(timer);
      error ? rejectExit(error) : resolveExit(true);
    };
    const onExit = () => finish();

    browser.once("exit", onExit);
    timer = scheduleTimeout(() => {
      if (browserHasExited(browser)) finish();
      else finish(new Error(`Browser child exit was not confirmed within ${timeoutMs} ms.`));
    }, timeoutMs);
    if (browserHasExited(browser)) finish();
  });
}

function closeMeasurementServer(
  server,
  timeoutMs,
  { scheduleTimeout = setTimeout, cancelTimeout = clearTimeout } = {}
) {
  return new Promise((resolveClose, rejectClose) => {
    let timer;
    let completed = false;
    const finish = (error) => {
      if (completed) return;
      completed = true;
      if (timer !== undefined) cancelTimeout(timer);
      error ? rejectClose(error) : resolveClose();
    };

    timer = scheduleTimeout(() => {
      if (completed) return;
      let destroyError;
      try {
        server.closeAllConnections?.();
      } catch (error) {
        destroyError = error;
      }
      finish(
        new Error(`Local measurement server close was not confirmed within ${timeoutMs} ms.`, {
          cause: destroyError,
        })
      );
    }, timeoutMs);

    try {
      server.close((error) =>
        finish(
          error ? new Error("Local measurement server close failed.", { cause: error }) : undefined
        )
      );
    } catch (error) {
      finish(new Error("Local measurement server close failed.", { cause: error }));
    }
  });
}

export async function cleanupMeasurementResources(
  { browser, server, profile },
  { exitTimeoutMs = DEFAULT_BROWSER_EXIT_TIMEOUT_MS, removeProfile = rm, ...timers } = {}
) {
  const errors = [];
  let browserExited = !browser || browserHasExited(browser);

  if (browser && !browserExited) {
    let killReturnedFalse = false;
    try {
      killReturnedFalse = !browser.kill();
    } catch (error) {
      errors.push(new Error("Browser child kill() failed.", { cause: error }));
    }

    try {
      await waitForBrowserExit(browser, exitTimeoutMs, timers);
      browserExited = true;
    } catch (error) {
      browserExited = browserHasExited(browser);
      if (killReturnedFalse && !browserExited) {
        errors.push(new Error("Browser child kill() returned false before exit was confirmed."));
      }
      errors.push(error);
    }
  }

  if (server?.listening) {
    try {
      await closeMeasurementServer(server, exitTimeoutMs, timers);
    } catch (error) {
      errors.push(error);
    }
  }

  if (profile && browserExited) {
    try {
      await removeProfile(profile, { recursive: true, force: true });
    } catch (error) {
      errors.push(new Error("Browser profile cleanup failed.", { cause: error }));
    }
  } else if (profile) {
    errors.push(
      new Error(
        `Browser profile retained because exit for the specific child process was not confirmed: ${profile}`
      )
    );
  }

  return errors;
}

export async function runMeasurementLifecycle(operation, resources = {}, cleanupOptions = {}) {
  let result;
  let operationalError;
  try {
    result = await operation(resources);
  } catch (error) {
    operationalError = error;
  }

  const cleanupErrors = await cleanupMeasurementResources(resources, cleanupOptions);
  if (operationalError && cleanupErrors.length) {
    throw new AggregateError(
      [operationalError, ...cleanupErrors],
      "Measurement failed and one or more cleanup actions also failed.",
      { cause: operationalError }
    );
  }
  if (operationalError) throw operationalError;
  if (cleanupErrors.length) {
    throw new AggregateError(cleanupErrors, "One or more measurement cleanup actions failed.", {
      cause: cleanupErrors[0],
    });
  }
  return result;
}

export function createMeasurementConnection(
  browser,
  { scheduleTimeout = setTimeout, cancelTimeout = clearTimeout } = {}
) {
  let id = 0;
  let buffer = "";
  const pending = new Map();
  const eventHandlers = new Map();
  let browserFailure;
  function failBrowser(error) {
    browserFailure ??= error;
    for (const callback of pending.values()) {
      cancelTimeout(callback.timer);
      callback.reject(browserFailure);
    }
    pending.clear();
  }
  browser.on("error", failBrowser);
  browser.on("exit", (code) => {
    failBrowser(new Error(`Browser exited: ${code}`));
  });
  browser.stdio[3].on("error", failBrowser);
  browser.stdio[4].on("error", failBrowser);
  browser.stderr.resume();
  browser.stdio[4].setEncoding("utf8");
  browser.stdio[4].on("data", (chunk) => {
    buffer += chunk;
    let end;
    while ((end = buffer.indexOf("\0")) !== -1) {
      const message = JSON.parse(buffer.slice(0, end));
      buffer = buffer.slice(end + 1);
      if (message.id) {
        const callback = pending.get(message.id);
        if (callback) {
          pending.delete(message.id);
          cancelTimeout(callback.timer);
          message.error
            ? callback.reject(new Error(JSON.stringify(message.error)))
            : callback.resolve(message.result);
        }
      } else {
        eventHandlers.get(`${message.sessionId}:${message.method}`)?.(message.params);
      }
    }
  });
  function send(method, params = {}, sessionId) {
    return new Promise((resolveSend, reject) => {
      if (browserFailure) return reject(browserFailure);
      const requestId = ++id;
      const timer = scheduleTimeout(() => {
        pending.delete(requestId);
        reject(new Error(`CDP timeout: ${method}`));
      }, 15000);
      pending.set(requestId, { resolve: resolveSend, reject, timer });
      try {
        browser.stdio[3].write(`${JSON.stringify({ id: requestId, method, params, sessionId })}\0`);
      } catch (error) {
        failBrowser(error);
      }
    });
  }
  return { send, eventHandlers };
}

export async function navigateMeasurementPage(
  send,
  eventHandlers,
  sessionId,
  url,
  { scheduleTimeout = setTimeout, cancelTimeout = clearTimeout } = {}
) {
  const eventKey = `${sessionId}:Page.loadEventFired`;
  let timer;
  const cancelLoad = () => {
    cancelTimeout(timer);
    eventHandlers.delete(eventKey);
  };
  const loaded = new Promise((resolveLoaded, reject) => {
    timer = scheduleTimeout(() => {
      cancelLoad();
      reject(new Error("Page load timeout"));
    }, 15000);
    eventHandlers.set(eventKey, () => {
      cancelLoad();
      resolveLoaded();
    });
  });
  // Loading can time out while the navigation command is still pending.
  loaded.catch(() => {});
  try {
    const navigation = await send("Page.navigate", { url }, sessionId);
    if (navigation.errorText) throw new Error(navigation.errorText);
    await loaded;
  } finally {
    cancelLoad();
  }
}

export function installPerformanceObservers(
  targetWindow = globalThis.window,
  Observer = globalThis.PerformanceObserver
) {
  const state = (targetWindow.__measurement = { lcp: null, shifts: [] });
  new Observer((list) => {
    for (const entry of list.getEntries()) state.lcp = entry.startTime;
  }).observe({ type: "largest-contentful-paint", buffered: true });
  new Observer((list) => {
    for (const entry of list.getEntries()) {
      if (!entry.hadRecentInput) {
        state.shifts.push({
          time: entry.startTime,
          value: entry.value,
          sources: entry.sources.map((source) => source.node?.outerHTML?.slice(0, 200) ?? null),
        });
      }
    }
  }).observe({ type: "layout-shift", buffered: true });
}

export function extractPerformanceMetrics(
  targetWindow = globalThis.window,
  targetPerformance = globalThis.performance
) {
  const nav = targetPerformance.getEntriesByType("navigation")[0];
  const paint = targetPerformance.getEntriesByName("first-contentful-paint")[0];
  let max = 0;
  let sum = 0;
  let start = 0;
  let last = 0;
  for (const { time, value } of targetWindow.__measurement.shifts) {
    if (!sum || time - last >= 1000 || time - start >= 5000) {
      start = time;
      sum = 0;
    }
    sum += value;
    last = time;
    max = Math.max(max, sum);
  }
  return {
    lcp: targetWindow.__measurement.lcp,
    fcp: paint?.startTime ?? null,
    shifts: targetWindow.__measurement.shifts,
    ttfb: nav?.responseStart ?? null,
    cls: max,
    resources: targetPerformance
      .getEntriesByType("resource")
      .map((entry) => ({ name: entry.name, transferSize: entry.transferSize })),
    documentTransfer: nav?.transferSize ?? null,
  };
}

export async function runMeasurement({
  root = resolve("dist"),
  createProfile = () => mkdtemp(resolve(".performance-profile-")),
  spawnBrowser = spawn,
  delay = (milliseconds) => new Promise((resolveDelay) => setTimeout(resolveDelay, milliseconds)),
  log = console.log,
} = {}) {
  const resolvedRoot = resolve(root);
  const resources = {};
  return runMeasurementLifecycle(async () => {
    const profile = await createProfile();
    resources.profile = profile;
    const server = createServer(async (req, res) => {
      const pathname = new URL(req.url, "http://127.0.0.1").pathname;
      const relative =
        pathname === "/404.html"
          ? "404.html"
          : pathname.endsWith("/")
            ? `${pathname}index.html`
            : pathname;
      const file = resolve(resolvedRoot, `.${sep}${relative.replace(/^\/+/, "")}`);
      const fileRelativePath = relativePath(resolvedRoot, file);
      if (
        fileRelativePath === ".." ||
        fileRelativePath.startsWith(`..${sep}`) ||
        isAbsolute(fileRelativePath)
      ) {
        res.writeHead(403).end();
        return;
      }
      try {
        const bytes = await readFile(file);
        const type = file.endsWith(".html")
          ? "text/html; charset=utf-8"
          : file.endsWith(".js")
            ? "text/javascript"
            : file.endsWith(".css")
              ? "text/css"
              : file.endsWith(".png")
                ? "image/png"
                : "application/octet-stream";
        res
          .writeHead(200, {
            "content-type": type,
            "content-length": bytes.length,
            "cache-control": "no-store",
          })
          .end(bytes);
      } catch {
        res.writeHead(404).end();
      }
    });
    resources.server = server;
    await listenMeasurementServer(server);
    const port = server.address().port;
    const edge =
      process.env.EDGE_PATH || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
    const browser = spawnBrowser(
      edge,
      [
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-background-networking",
        "--disable-component-update",
        "--disable-sync",
        "--disable-features=msEdgeSidebarV2,msEdgeDiscover,OptimizationHints",
        "--proxy-server=127.0.0.1:9",
        "--proxy-bypass-list=127.0.0.1",
        "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
        `--user-data-dir=${profile}`,
        "--remote-debugging-pipe",
        "about:blank",
      ],
      { stdio: ["ignore", "ignore", "pipe", "pipe", "pipe"] }
    );
    resources.browser = browser;

    const { send, eventHandlers } = createMeasurementConnection(browser);
    const instrumentation = `(${installPerformanceObservers.toString()})()`;
    const extraction = `(${extractPerformanceMetrics.toString()})()`;
    const version = await send("Browser.getVersion");
    log(
      JSON.stringify({
        browser: version.product,
        protocol: version.protocolVersion,
        node: process.version,
        server: `127.0.0.1:${port}`,
      })
    );
    for (const [device, width, height, scale, mobile] of [
      ["desktop", 1365, 768, 1, false],
      ["mobile", 390, 844, 2.6, true],
    ]) {
      for (const route of ["/", "/privacy/", "/404.html"]) {
        for (let run = 1; run <= 5; run++) {
          const { browserContextId } = await send("Target.createBrowserContext", {
            disposeOnDetach: true,
          });
          const { targetId } = await send("Target.createTarget", {
            url: "about:blank",
            browserContextId,
          });
          const { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true });
          let externalRequests = 0;
          eventHandlers.set(`${sessionId}:Fetch.requestPaused`, (event) => {
            const local = event.request.url.startsWith(`http://127.0.0.1:${port}/`);
            if (!local) externalRequests++;
            send(
              local ? "Fetch.continueRequest" : "Fetch.failRequest",
              local
                ? { requestId: event.requestId }
                : { requestId: event.requestId, errorReason: "BlockedByClient" },
              sessionId
            ).catch(() => {});
          });
          await send("Page.enable", {}, sessionId);
          await send("Runtime.enable", {}, sessionId);
          await send("Network.enable", {}, sessionId);
          await send("Network.setCacheDisabled", { cacheDisabled: true }, sessionId);
          await send("Network.setBypassServiceWorker", { bypass: true }, sessionId);
          await send("Fetch.enable", { patterns: [{ urlPattern: "*" }] }, sessionId);
          await send(
            "Emulation.setDeviceMetricsOverride",
            { width, height, deviceScaleFactor: scale, mobile },
            sessionId
          );
          await send(
            "Page.addScriptToEvaluateOnNewDocument",
            { source: instrumentation },
            sessionId
          );
          await navigateMeasurementPage(
            send,
            eventHandlers,
            sessionId,
            `http://127.0.0.1:${port}${route}`
          );
          await delay(3000);
          const result = await send(
            "Runtime.evaluate",
            { expression: extraction, returnByValue: true },
            sessionId
          );
          if (
            result.exceptionDetails ||
            result.result.value?.lcp == null ||
            result.result.value?.fcp == null
          )
            throw new Error(`Missing measurements: ${JSON.stringify(result)}`);
          log(JSON.stringify({ device, route, run, externalRequests, ...result.result.value }));
          eventHandlers.delete(`${sessionId}:Fetch.requestPaused`);
          await send("Target.disposeBrowserContext", { browserContextId });
        }
      }
    }
  }, resources);
}

export const CANONICAL_ORIGIN = "https://jamula.net";
export const CANONICAL_SITEMAP_INDEX_URL = "https://jamula.net/sitemap-index.xml";
export const CANONICAL_CHILD_SITEMAP_URL = "https://jamula.net/sitemap-0.xml";
export const CANONICAL_GSC_PROPERTY = "sc-domain:jamula.net";
export const MIN_EVIDENCE_IMPRESSIONS = 30;
export const HTML_ROUTE_BUDGET_BYTES = 75 * 1024;
export const CSS_ROUTE_BUDGET_BYTES = 100 * 1024;
export const JS_ROUTE_BUDGET_BYTES = 225 * 1024;
export const FONT_ROUTE_BUDGET_BYTES = 120 * 1024;
export const MAX_FONT_FILES_PER_ROUTE = 2;
export const IMAGE_ROUTE_BUDGET_BYTES = 450 * 1024;
export const INITIAL_TRANSFER_BUDGET_BYTES = 900 * 1024;
export const EXPECTED_CANONICAL_SITEMAP_URLS = Object.freeze([
  "https://jamula.net/",
  "https://jamula.net/privacy/",
  "https://jamula.net/tech/",
  "https://jamula.net/tech/evidence-gated-static-delivery/",
]);

const SITEMAP_XMLNS = "http://www.sitemaps.org/schemas/sitemap/0.9";
const APPROVED_SITE_HOSTS = new Set([
  "jamula.net",
  "www.jamula.net",
  "jamula.com",
  "www.jamula.com",
]);

const EXPECTED_ORGANIZATION_SCHEMA = Object.freeze({
  "@context": "https://schema.org",
  "@type": "Organization",
  "@id": "https://jamula.net/#organization",
  name: "Jamula",
  url: "https://jamula.net/",
  logo: "https://jamula.net/apple-touch-icon.png",
});

function isContainedPath(rootDir, candidatePath) {
  const rel = relativePath(rootDir, candidatePath);
  return rel !== ".." && !rel.startsWith(`..${sep}`) && !isAbsolute(rel);
}

async function collectDistHtmlFiles(rootDir, currentDir, initialEntries = null) {
  const entries = initialEntries || (await readdir(currentDir, { withFileTypes: true }));
  const files = [];
  for (const entry of entries) {
    const fullPath = join(currentDir, entry.name);
    if (entry.isDirectory()) {
      files.push(...(await collectDistHtmlFiles(rootDir, fullPath)));
    } else if (entry.isFile() && entry.name.endsWith(".html")) {
      files.push({
        fullPath,
        relativeFile: relativePath(rootDir, fullPath).split(sep).join("/"),
      });
    }
  }
  return files.sort((a, b) => a.relativeFile.localeCompare(b.relativeFile));
}

function routeFromRelativeHtml(relativeFile) {
  if (relativeFile === "index.html") return "/";
  if (relativeFile.endsWith("/index.html")) {
    return `/${relativeFile.slice(0, -"index.html".length)}`;
  }
  return `/${relativeFile}`;
}

function parseSitemapXmlLocations(xmlText, expectedRootLocal, entryLocal) {
  const parser = new SaxesParser({ xmlns: true });
  const locations = [];
  const stack = [];
  let rootElement = null;
  let currentLocText = null;

  parser.on("opentag", (tag) => {
    if (!rootElement) {
      rootElement = { local: tag.local, uri: tag.uri };
    }
    stack.push({ local: tag.local, uri: tag.uri });
    if (
      stack.length === 3 &&
      stack[0].local === expectedRootLocal &&
      stack[0].uri === SITEMAP_XMLNS &&
      stack[1].local === entryLocal &&
      stack[1].uri === SITEMAP_XMLNS &&
      tag.local === "loc" &&
      tag.uri === SITEMAP_XMLNS
    ) {
      currentLocText = "";
    }
  });

  parser.on("text", (text) => {
    if (currentLocText !== null) {
      currentLocText += text;
    }
  });

  parser.on("closetag", () => {
    if (currentLocText !== null && stack.length === 3) {
      locations.push(currentLocText.trim());
      currentLocText = null;
    }
    stack.pop();
  });

  parser.write(xmlText).close();

  if (
    !rootElement ||
    rootElement.local !== expectedRootLocal ||
    rootElement.uri !== SITEMAP_XMLNS
  ) {
    throw new Error(`Expected <${expectedRootLocal} xmlns="${SITEMAP_XMLNS}"> root element.`);
  }
  return locations;
}

function extractCssAssetRefs(cssText) {
  const withoutComments = cssText.replace(/\/\*[\s\S]*?\*\//g, "");
  const refs = [];
  for (const match of withoutComments.matchAll(
    /@import\s+(?:url\(\s*)?["']([^"']+)["']\s*\)?|url\(\s*["']?([^"')]+?)["']?\s*\)/gi
  )) {
    const candidate = (match[1] || match[2] || "").trim();
    if (candidate && !/^(?:data:|#)/i.test(candidate)) {
      refs.push(candidate);
    }
  }
  return refs;
}

function extractJsModuleRefs(jsText) {
  const withoutComments = jsText.replace(/\/\*[\s\S]*?\*\/|^\s*\/\/.*$/gm, "");
  const refs = [];
  for (const match of withoutComments.matchAll(
    /\bimport\s*(?:["']([^"']+)["']|\(\s*["']([^"']+)["']\s*\))|\b(?:import|export)(?:[\s*{][^"';]*?from)\s*["']([^"']+)["']/g
  )) {
    const candidate = (match[1] || match[2] || match[3] || "").trim();
    if (/^(?:\/|\.\.?\/|https?:\/\/)/i.test(candidate)) {
      refs.push(candidate);
    }
  }
  return refs;
}

function classifyAssetKind(filePath, fallbackKind) {
  const ext = extname(filePath).toLowerCase();
  if (ext === ".css") return "css";
  if (ext === ".js" || ext === ".mjs") return "js";
  if (ext === ".woff2" || ext === ".woff" || ext === ".ttf" || ext === ".otf") return "font";
  if ([".png", ".jpg", ".jpeg", ".webp", ".avif", ".gif", ".svg", ".ico"].includes(ext)) {
    return "image";
  }
  return fallbackKind;
}

function inspectHtmlDocument(html) {
  const titles = [];
  const descriptions = [];
  const canonicals = [];
  const robotsDirectives = [];
  const jsonLdBlocks = [];
  const initialResources = [];

  function walk(node) {
    if (node.tagName) {
      const attrs = Object.fromEntries(node.attrs.map(({ name, value }) => [name, value]));
      const textContent = () =>
        node.childNodes
          .filter((child) => child.nodeName === "#text")
          .map((child) => child.value)
          .join("");
      if (node.tagName === "title" && node.namespaceURI === "http://www.w3.org/1999/xhtml") {
        titles.push(textContent().trim());
      } else if (node.tagName === "meta") {
        const metaName = (attrs.name || "").toLowerCase();
        if (metaName === "description") {
          descriptions.push((attrs.content || "").trim());
        } else if (metaName === "robots" || metaName === "googlebot") {
          for (const token of (attrs.content || "").split(",")) {
            const cleaned = token.trim().toLowerCase();
            if (cleaned) robotsDirectives.push(cleaned);
          }
        }
      } else if (node.tagName === "style") {
        for (const cssRef of extractCssAssetRefs(textContent())) {
          initialResources.push({ ref: cssRef, kind: "other" });
        }
      } else if (node.tagName === "link") {
        const relTokens = (attrs.rel || "").toLowerCase().split(/\s+/);
        if (relTokens.includes("canonical")) {
          canonicals.push((attrs.href || "").trim());
        }
        if (attrs.href) {
          const href = attrs.href.trim();
          if (relTokens.includes("stylesheet")) {
            initialResources.push({ ref: href, kind: "css" });
          } else if (relTokens.includes("modulepreload")) {
            initialResources.push({ ref: href, kind: "js" });
          } else if (relTokens.includes("preload")) {
            const asType = (attrs.as || "").toLowerCase();
            const preloadKind =
              asType === "style"
                ? "css"
                : asType === "script"
                  ? "js"
                  : asType === "font"
                    ? "font"
                    : asType === "image"
                      ? "image"
                      : "other";
            initialResources.push({ ref: href, kind: preloadKind });
          }
        }
      } else if (node.tagName === "script") {
        if (attrs.src) {
          initialResources.push({ ref: attrs.src.trim(), kind: "js" });
        }
        if ((attrs.type || "").toLowerCase() === "application/ld+json") {
          jsonLdBlocks.push(textContent().trim());
        }
      } else if (
        (node.tagName === "img" || node.tagName === "source") &&
        (attrs.loading || "").toLowerCase() !== "lazy"
      ) {
        if (attrs.src) {
          initialResources.push({ ref: attrs.src.trim(), kind: "image" });
        }
        if (attrs.srcset) {
          for (const candidate of attrs.srcset.split(",")) {
            const urlToken = candidate.trim().split(/\s+/)[0];
            if (urlToken) initialResources.push({ ref: urlToken, kind: "image" });
          }
        }
      }
    }
    if (node.childNodes) {
      for (const child of node.childNodes) walk(child);
    }
  }

  walk(parseHtml(html));
  return { titles, descriptions, canonicals, robotsDirectives, jsonLdBlocks, initialResources };
}

function validateHomepageOrganizationJsonLd(jsonLdBlocks) {
  if (jsonLdBlocks.length !== 1) {
    return {
      present: jsonLdBlocks.length > 0,
      valid: false,
      id: null,
      url: null,
      errors: ["index.html: homepage must contain exactly one application/ld+json script block."],
    };
  }
  let parsed;
  try {
    parsed = JSON.parse(jsonLdBlocks[0]);
  } catch {
    return {
      present: true,
      valid: false,
      id: null,
      url: null,
      errors: ["index.html: Organization JSON-LD is not valid JSON."],
    };
  }
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    return {
      present: true,
      valid: false,
      id: null,
      url: null,
      errors: ["index.html: Organization JSON-LD must be a JSON object."],
    };
  }
  const schemaErrors = [];
  for (const [key, expectedValue] of Object.entries(EXPECTED_ORGANIZATION_SCHEMA)) {
    if (parsed[key] !== expectedValue) {
      schemaErrors.push(
        `index.html: Organization JSON-LD property '${key}' must equal '${expectedValue}'.`
      );
    }
  }
  const extraKeys = Object.keys(parsed).filter((key) => !(key in EXPECTED_ORGANIZATION_SCHEMA));
  if (extraKeys.length > 0) {
    schemaErrors.push(
      `index.html: Organization JSON-LD contains unexpected properties: ${extraKeys.sort().join(", ")}.`
    );
  }
  return {
    present: true,
    valid: schemaErrors.length === 0,
    id: typeof parsed["@id"] === "string" ? parsed["@id"] : null,
    url: typeof parsed.url === "string" ? parsed.url : null,
    errors: schemaErrors,
  };
}

export async function auditBuiltSeoBaseline(distDir) {
  if (typeof distDir !== "string" || !distDir.trim()) {
    return {
      ok: false,
      status: "failed",
      distDir: null,
      canonicalOrigin: CANONICAL_ORIGIN,
      robotsTxt: null,
      sitemap: null,
      organizationSchema: null,
      routes: [],
      errors: ["distDir must be a non-empty directory path."],
    };
  }

  const resolvedRoot = resolve(distDir);
  let rootEntries;
  try {
    rootEntries = await readdir(resolvedRoot, { withFileTypes: true });
  } catch {
    return {
      ok: false,
      status: "failed",
      distDir: resolvedRoot,
      canonicalOrigin: CANONICAL_ORIGIN,
      robotsTxt: null,
      sitemap: null,
      organizationSchema: null,
      routes: [],
      errors: [`Built site directory does not exist: ${resolvedRoot}`],
    };
  }

  const errors = [];
  const expectedRobotsDirectives = [
    "User-agent: *",
    "Allow: /",
    `Sitemap: ${CANONICAL_SITEMAP_INDEX_URL}`,
  ];

  let robotsTxt = { present: false, bytes: 0, allowsAll: false, sitemapUrl: null };
  try {
    const robotsBuffer = await readFile(join(resolvedRoot, "robots.txt"));
    const directives = robotsBuffer
      .toString("utf8")
      .split(/\r?\n/)
      .map((line) => line.split("#")[0].trim())
      .filter(Boolean);
    const sitemapLines = directives
      .filter((line) => /^sitemap:/i.test(line))
      .map((line) => line.replace(/^sitemap:\s*/i, ""));
    const nonSitemapDirectives = directives.filter((line) => !/^sitemap:/i.test(line));
    const allowsAll =
      nonSitemapDirectives.length === 2 &&
      nonSitemapDirectives[0] === "User-agent: *" &&
      nonSitemapDirectives[1] === "Allow: /";
    const sitemapUrl = sitemapLines.length === 1 ? sitemapLines[0] : null;
    const matchesApprovedPolicy =
      directives.length === expectedRobotsDirectives.length &&
      directives.every((line, index) => line === expectedRobotsDirectives[index]);
    robotsTxt = { present: true, bytes: robotsBuffer.length, allowsAll, sitemapUrl };
    if (!allowsAll) {
      errors.push(
        "robots.txt must match the approved public-crawling policy ('User-agent: *' and 'Allow: /' only, with no crawler-blocking groups)."
      );
    }
    if (sitemapUrl !== CANONICAL_SITEMAP_INDEX_URL || !matchesApprovedPolicy) {
      errors.push(`robots.txt must declare exactly 'Sitemap: ${CANONICAL_SITEMAP_INDEX_URL}'.`);
    }
  } catch {
    errors.push("robots.txt is missing from built site.");
  }

  const childSitemaps = [];
  const sitemapUrls = [];
  let sitemapIndexBytes = 0;
  let childSitemapBytes = 0;
  let sitemapIndexPresent = true;
  let indexXml = "";
  try {
    const indexBuffer = await readFile(join(resolvedRoot, "sitemap-index.xml"));
    sitemapIndexBytes = indexBuffer.length;
    indexXml = indexBuffer.toString("utf8");
  } catch {
    sitemapIndexPresent = false;
    errors.push("sitemap-index.xml is missing from built site.");
  }

  if (sitemapIndexPresent) {
    let parsedIndexLocations = null;
    try {
      parsedIndexLocations = parseSitemapXmlLocations(indexXml, "sitemapindex", "sitemap");
    } catch {
      errors.push("sitemap-index.xml must contain a valid sitemapindex root element.");
    }
    if (parsedIndexLocations !== null) {
      childSitemaps.push(...parsedIndexLocations);
      if (!childSitemaps.includes(CANONICAL_CHILD_SITEMAP_URL)) {
        errors.push(`sitemap-index.xml must reference '${CANONICAL_CHILD_SITEMAP_URL}'.`);
      }
      for (const childUrl of childSitemaps) {
        let parsedChild;
        try {
          parsedChild = new URL(childUrl);
        } catch {
          errors.push(`sitemap-index.xml contains an invalid sitemap URL: ${childUrl}`);
          continue;
        }
        if (parsedChild.origin !== CANONICAL_ORIGIN || parsedChild.search || parsedChild.hash) {
          errors.push(`sitemap-index.xml contains a non-canonical sitemap URL: ${childUrl}`);
          continue;
        }
        let decodedChildPathname;
        try {
          decodedChildPathname = decodeURIComponent(parsedChild.pathname);
        } catch {
          errors.push(`sitemap-index.xml contains an invalid sitemap URL: ${childUrl}`);
          continue;
        }
        const childFile = resolve(
          resolvedRoot,
          `.${sep}${decodedChildPathname.replace(/^\/+/, "")}`
        );
        if (!isContainedPath(resolvedRoot, childFile)) {
          errors.push(`sitemap-index.xml references a path outside dist: ${childUrl}`);
          continue;
        }
        let childBuffer;
        try {
          childBuffer = await readFile(childFile);
        } catch {
          errors.push(`sitemap-index.xml references a missing sitemap file: ${childUrl}`);
          continue;
        }
        childSitemapBytes += childBuffer.length;
        try {
          const childLocs = parseSitemapXmlLocations(childBuffer.toString("utf8"), "urlset", "url");
          sitemapUrls.push(...childLocs);
        } catch {
          errors.push(`${parsedChild.pathname} must contain a valid urlset root element.`);
        }
      }
    }
  }

  if (new Set(sitemapUrls).size !== sitemapUrls.length) {
    errors.push("Sitemap contains duplicate <loc> URLs.");
  }
  for (const locUrl of sitemapUrls) {
    let parsedLoc;
    try {
      parsedLoc = new URL(locUrl);
    } catch {
      errors.push(`Sitemap contains an invalid <loc> URL: ${locUrl}`);
      continue;
    }
    if (parsedLoc.origin !== CANONICAL_ORIGIN || parsedLoc.search || parsedLoc.hash) {
      errors.push(`Sitemap contains a non-canonical <loc> URL: ${locUrl}`);
    }
  }
  const excludes404 = !sitemapUrls.some((locUrl) => /\/404(?:\.html|\/)?$/.test(locUrl));
  if (!excludes404) {
    errors.push("Sitemap must exclude 404 error routes.");
  }
  const sitemapUrlSet = new Set(sitemapUrls);
  for (const expectedUrl of EXPECTED_CANONICAL_SITEMAP_URLS) {
    if (!sitemapUrlSet.has(expectedUrl)) {
      errors.push(`Sitemap is missing required canonical URL: ${expectedUrl}`);
    }
  }

  const htmlFiles = await collectDistHtmlFiles(resolvedRoot, resolvedRoot, rootEntries);
  if (htmlFiles.length === 0) {
    errors.push("Built site contains no HTML files.");
  } else if (!htmlFiles.some((entry) => entry.relativeFile === "404.html")) {
    errors.push("404.html is missing from built site.");
  }

  const assetCache = new Map();
  async function loadLocalAsset(ownerFullPath, relativeOwner, assetRef) {
    if (/^(?:data:|#)/i.test(assetRef)) {
      return null;
    }
    let parsedRef;
    try {
      parsedRef = new URL(assetRef, CANONICAL_ORIGIN);
    } catch {
      errors.push(`${relativeOwner}: invalid asset URL '${assetRef}'.`);
      return null;
    }
    if (parsedRef.origin !== CANONICAL_ORIGIN) {
      errors.push(`${relativeOwner}: unexpected external asset '${assetRef}'.`);
      return null;
    }
    let decodedPathname;
    let decodedRelativeRef;
    try {
      decodedPathname = decodeURIComponent(parsedRef.pathname);
      decodedRelativeRef = decodeURIComponent(assetRef.split(/[?#]/, 1)[0]);
    } catch {
      errors.push(`${relativeOwner}: invalid asset URL '${assetRef}'.`);
      return null;
    }
    const assetPath =
      assetRef.startsWith("/") || /^https?:\/\//i.test(assetRef)
        ? resolve(resolvedRoot, `.${sep}${decodedPathname.replace(/^\/+/, "")}`)
        : resolve(dirname(ownerFullPath), decodedRelativeRef);
    if (!isContainedPath(resolvedRoot, assetPath)) {
      errors.push(`${relativeOwner}: asset escapes dist root '${assetRef}'.`);
      return null;
    }
    if (assetCache.has(assetPath)) {
      return assetCache.get(assetPath);
    }
    try {
      const assetBuffer = await readFile(assetPath);
      const kind = classifyAssetKind(assetPath, "other");
      const entry = {
        assetPath,
        bytes: assetBuffer.length,
        text: kind === "css" || kind === "js" ? assetBuffer.toString("utf8") : "",
      };
      assetCache.set(assetPath, entry);
      return entry;
    } catch {
      errors.push(`${relativeOwner}: missing local asset '${assetRef}'.`);
      return null;
    }
  }

  let organizationSchema = { present: false, valid: false, id: null, url: null };
  const routes = [];
  const discoveredIndexableCanonicals = new Set();

  for (const { fullPath, relativeFile } of htmlFiles) {
    const htmlBuffer = await readFile(fullPath);
    const htmlBytes = htmlBuffer.length;
    const route = routeFromRelativeHtml(relativeFile);
    const is404 = relativeFile === "404.html";
    const expectedCanonical = is404 ? `${CANONICAL_ORIGIN}/404/` : `${CANONICAL_ORIGIN}${route}`;
    const inspected = inspectHtmlDocument(htmlBuffer.toString("utf8"));

    if (inspected.titles.length !== 1 || !inspected.titles[0]) {
      errors.push(`${relativeFile}: expected exactly one non-empty <title>.`);
    }
    if (inspected.descriptions.length !== 1 || !inspected.descriptions[0]) {
      errors.push(`${relativeFile}: expected exactly one non-empty <meta name="description">.`);
    }
    if (inspected.canonicals.length !== 1 || inspected.canonicals[0] !== expectedCanonical) {
      errors.push(
        `${relativeFile}: expected canonical '${expectedCanonical}', received '${inspected.canonicals.join(", ")}'.`
      );
    }
    if (
      !is404 &&
      inspected.robotsDirectives.some(
        (directive) => directive === "noindex" || directive === "none"
      )
    ) {
      errors.push(
        `${relativeFile}: indexable canonical route must not declare noindex/none robots directives (${inspected.robotsDirectives.join(", ")}).`
      );
    }

    let cssBytes = 0;
    let jsBytes = 0;
    let imageBytes = 0;
    let fontBytes = 0;
    let fontFiles = 0;
    let otherAssetBytes = 0;
    const visitedRouteAssets = new Set();

    async function walkRouteAsset(ownerFullPath, assetRef, fallbackKind) {
      const loaded = await loadLocalAsset(ownerFullPath, relativeFile, assetRef);
      if (!loaded || visitedRouteAssets.has(loaded.assetPath)) {
        return;
      }
      visitedRouteAssets.add(loaded.assetPath);
      const effectiveKind = classifyAssetKind(loaded.assetPath, fallbackKind);
      if (effectiveKind === "css") {
        cssBytes += loaded.bytes;
        for (const subRef of extractCssAssetRefs(loaded.text)) {
          await walkRouteAsset(loaded.assetPath, subRef, "other");
        }
      } else if (effectiveKind === "js") {
        jsBytes += loaded.bytes;
        for (const subRef of extractJsModuleRefs(loaded.text)) {
          await walkRouteAsset(loaded.assetPath, subRef, "js");
        }
      } else if (effectiveKind === "font") {
        fontBytes += loaded.bytes;
        fontFiles++;
      } else if (effectiveKind === "image") {
        imageBytes += loaded.bytes;
      } else {
        otherAssetBytes += loaded.bytes;
      }
    }

    for (const resource of inspected.initialResources) {
      await walkRouteAsset(fullPath, resource.ref, resource.kind);
    }

    const totalInitialBytes =
      htmlBytes + cssBytes + jsBytes + imageBytes + fontBytes + otherAssetBytes;
    if (htmlBytes > HTML_ROUTE_BUDGET_BYTES) {
      errors.push(
        `${relativeFile}: HTML size ${htmlBytes} B exceeds ${HTML_ROUTE_BUDGET_BYTES} B budget.`
      );
    }
    if (cssBytes > CSS_ROUTE_BUDGET_BYTES) {
      errors.push(
        `${relativeFile}: CSS size ${cssBytes} B exceeds ${CSS_ROUTE_BUDGET_BYTES} B budget.`
      );
    }
    if (jsBytes > JS_ROUTE_BUDGET_BYTES) {
      errors.push(
        `${relativeFile}: JavaScript size ${jsBytes} B exceeds ${JS_ROUTE_BUDGET_BYTES} B budget.`
      );
    }
    if (fontBytes > FONT_ROUTE_BUDGET_BYTES || fontFiles > MAX_FONT_FILES_PER_ROUTE) {
      errors.push(
        `${relativeFile}: initial fonts (${fontBytes} B across ${fontFiles} files) exceed ${FONT_ROUTE_BUDGET_BYTES} B / ${MAX_FONT_FILES_PER_ROUTE}-file budget.`
      );
    }
    if (imageBytes > IMAGE_ROUTE_BUDGET_BYTES) {
      errors.push(
        `${relativeFile}: initial imagery size ${imageBytes} B exceeds ${IMAGE_ROUTE_BUDGET_BYTES} B budget.`
      );
    }
    if (totalInitialBytes > INITIAL_TRANSFER_BUDGET_BYTES) {
      errors.push(
        `${relativeFile}: initial static asset size ${totalInitialBytes} B exceeds ${INITIAL_TRANSFER_BUDGET_BYTES} B budget.`
      );
    }

    let hasOrganizationSchema = false;
    if (route === "/") {
      const orgCheck = validateHomepageOrganizationJsonLd(inspected.jsonLdBlocks);
      organizationSchema = {
        present: orgCheck.present,
        valid: orgCheck.valid,
        id: orgCheck.id,
        url: orgCheck.url,
      };
      hasOrganizationSchema = orgCheck.valid;
      errors.push(...orgCheck.errors);
    }

    const inSitemap = sitemapUrlSet.has(expectedCanonical);
    if (!is404) {
      discoveredIndexableCanonicals.add(expectedCanonical);
      if (!inSitemap) {
        errors.push(
          `${relativeFile}: indexable canonical URL '${expectedCanonical}' is missing from sitemap.`
        );
      }
    }

    routes.push({
      route,
      file: relativeFile,
      canonicalUrl: inspected.canonicals[0] || null,
      title: inspected.titles[0] || null,
      metaDescription: inspected.descriptions[0] || null,
      robotsDirectives: inspected.robotsDirectives,
      hasOrganizationSchema,
      inSitemap,
      htmlBytes,
      cssBytes,
      jsBytes,
      imageBytes,
      fontBytes,
      otherAssetBytes,
      totalInitialBytes,
    });
  }

  for (const locUrl of sitemapUrls) {
    if (!discoveredIndexableCanonicals.has(locUrl)) {
      errors.push(`Sitemap <loc> has no matching indexable HTML route in dist: ${locUrl}`);
    }
  }

  return {
    ok: errors.length === 0,
    status: errors.length === 0 ? "verified" : "failed",
    distDir: resolvedRoot,
    canonicalOrigin: CANONICAL_ORIGIN,
    robotsTxt,
    sitemap: {
      indexUrl: CANONICAL_SITEMAP_INDEX_URL,
      indexBytes: sitemapIndexBytes,
      childSitemaps,
      childSitemapBytes,
      urls: sitemapUrls,
      excludes404,
    },
    organizationSchema,
    routes,
    errors,
  };
}

function parseCsvTable(csvText, { allowEmptyDataRows = false } = {}) {
  const normalized = String(csvText)
    .replace(/^\uFEFF/, "")
    .replace(/\r\n/g, "\n")
    .trim();
  if (!normalized) {
    throw new Error("CSV content is empty.");
  }

  const rows = [];
  let currentField = "";
  let currentRow = [];
  let inQuotes = false;

  for (let i = 0; i < normalized.length; i++) {
    const ch = normalized[i];
    if (inQuotes) {
      if (ch === '"') {
        if (normalized[i + 1] === '"') {
          currentField += '"';
          i++;
        } else {
          inQuotes = false;
        }
      } else {
        currentField += ch;
      }
    } else if (ch === '"') {
      inQuotes = true;
    } else if (ch === ",") {
      currentRow.push(currentField.trim());
      currentField = "";
    } else if (ch === "\n") {
      currentRow.push(currentField.trim());
      rows.push(currentRow);
      currentRow = [];
      currentField = "";
    } else {
      currentField += ch;
    }
  }

  if (inQuotes) {
    throw new Error("CSV contains an unterminated quoted field.");
  }
  currentRow.push(currentField.trim());
  rows.push(currentRow);

  const [headers, ...dataRows] = rows;
  if (headers.some((header) => !header)) {
    throw new Error("CSV must include non-empty headers.");
  }
  const normalizedHeaders = headers.map((header) => header.toLowerCase());
  const duplicateHeader = normalizedHeaders.find(
    (header, index) => normalizedHeaders.indexOf(header) !== index
  );
  if (duplicateHeader) {
    throw new Error(`CSV contains duplicate header '${duplicateHeader}'.`);
  }
  if (!allowEmptyDataRows && dataRows.length === 0) {
    throw new Error("CSV must include at least one data row.");
  }

  const records = dataRows.map((cells, rowIndex) => {
    if (cells.length !== headers.length) {
      throw new Error(
        `CSV row ${rowIndex + 2} has ${cells.length} columns; expected ${headers.length}.`
      );
    }
    return Object.fromEntries(headers.map((header, idx) => [header, cells[idx]]));
  });
  return { headers, records };
}

export function parseCsvRecords(csvText, options) {
  return parseCsvTable(csvText, options).records;
}

function isValidIsoDate(value) {
  if (typeof value !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return false;
  }
  const parsed = new Date(`${value}T00:00:00.000Z`);
  return !Number.isNaN(parsed.getTime()) && parsed.toISOString().slice(0, 10) === value;
}

function getCaseInsensitiveField(record, fieldName) {
  const target = fieldName.toLowerCase();
  const matchKey = Object.keys(record).find((key) => key.toLowerCase() === target);
  return matchKey ? record[matchKey] : undefined;
}

function parseNonNegativeNumber(rawValue, label) {
  if (typeof rawValue === "number") {
    if (!Number.isFinite(rawValue) || rawValue < 0) {
      throw new Error(`${label} must be a finite non-negative number.`);
    }
    return rawValue;
  }
  const cleaned = String(rawValue ?? "")
    .replace(/,/g, "")
    .trim();
  if (!/^\d+(?:\.\d+)?$/.test(cleaned)) {
    throw new Error(`${label} must be a non-negative number, received '${rawValue}'.`);
  }
  return Number(cleaned);
}

function parseNonNegativeInteger(rawValue, label) {
  const number = parseNonNegativeNumber(rawValue, label);
  if (!Number.isInteger(number)) {
    throw new Error(`${label} must be a non-negative integer, received '${rawValue}'.`);
  }
  return number;
}

function parseCtrPercent(rawValue, impressions) {
  if (rawValue === undefined || rawValue === null || rawValue === "") {
    return 0;
  }
  if (typeof rawValue === "number") {
    if (!Number.isFinite(rawValue) || rawValue < 0 || rawValue > 100) {
      throw new Error(`CTR must be between 0 and 100, received '${rawValue}'.`);
    }
    return rawValue;
  }
  const trimmed = String(rawValue).trim();
  if ((trimmed === "--" || trimmed === "-") && impressions === 0) {
    return 0;
  }
  const withoutPercent = trimmed.endsWith("%") ? trimmed.slice(0, -1).trim() : trimmed;
  if (!/^\d+(?:\.\d+)?$/.test(withoutPercent)) {
    throw new Error(`CTR must be a valid percentage, received '${rawValue}'.`);
  }
  const value = Number(withoutPercent);
  if (value > 100) {
    throw new Error(`CTR cannot exceed 100%, received '${rawValue}'.`);
  }
  return value;
}

function parsePositionValue(rawValue, impressions) {
  if (impressions === 0) {
    const text = String(rawValue ?? "").trim();
    if (!text || text === "--" || text === "-" || text === "0") {
      return null;
    }
  }
  const parsed = parseNonNegativeNumber(rawValue, "Position");
  if (impressions > 0 && parsed < 1) {
    throw new Error(`Position must be >= 1 when impressions > 0, received '${rawValue}'.`);
  }
  return impressions === 0 ? null : parsed;
}

function summarizePerformanceCsv(csvText) {
  const records = parseCsvRecords(csvText);
  const dates = [];
  const seenDates = new Set();
  let totalClicks = 0;
  let totalImpressions = 0;
  let weightedPositionSum = 0;
  let singleRowCtr = null;

  for (const record of records) {
    const clicksRaw = getCaseInsensitiveField(record, "Clicks");
    const impressionsRaw = getCaseInsensitiveField(record, "Impressions");
    const ctrRaw = getCaseInsensitiveField(record, "CTR");
    const positionRaw = getCaseInsensitiveField(record, "Position");
    if (
      clicksRaw === undefined ||
      impressionsRaw === undefined ||
      ctrRaw === undefined ||
      positionRaw === undefined
    ) {
      throw new Error(
        "Performance CSV must contain Clicks, Impressions, CTR, and Position columns."
      );
    }

    const dateVal = getCaseInsensitiveField(record, "Date");
    if (dateVal !== undefined) {
      if (!isValidIsoDate(dateVal)) {
        throw new Error(`Performance CSV contains invalid Date '${dateVal}'.`);
      }
      if (seenDates.has(dateVal)) {
        throw new Error(`Performance CSV contains duplicate Date '${dateVal}'.`);
      }
      seenDates.add(dateVal);
      dates.push(dateVal);
    } else if (records.length > 1) {
      throw new Error(
        "Summary Performance CSV without a Date column must contain exactly one aggregate row."
      );
    }

    const clicks = parseNonNegativeNumber(clicksRaw, "Clicks");
    const impressions = parseNonNegativeNumber(impressionsRaw, "Impressions");
    const ctrPercent = parseCtrPercent(ctrRaw, impressions);
    const position = parsePositionValue(positionRaw, impressions);

    totalClicks += clicks;
    totalImpressions += impressions;
    if (position !== null) {
      weightedPositionSum += position * impressions;
    }
    singleRowCtr = ctrPercent;
  }

  dates.sort();
  return {
    derivedStartDate: dates.length > 0 ? dates[0] : null,
    derivedEndDate: dates.length > 0 ? dates[dates.length - 1] : null,
    metrics: {
      clicks: totalClicks,
      impressions: totalImpressions,
      ctrPercent:
        totalImpressions > 0
          ? Number(((totalClicks / totalImpressions) * 100).toFixed(4))
          : records.length === 1
            ? singleRowCtr
            : 0,
      averagePosition:
        totalImpressions > 0 ? Number((weightedPositionSum / totalImpressions).toFixed(2)) : null,
      rowCount: records.length,
    },
  };
}

function summarizePerformanceCoverageCsv(csvText, labels, label) {
  const { headers, records } = parseCsvTable(csvText, { allowEmptyDataRows: true });
  let totalClicks = 0;
  let totalImpressions = 0;
  if (
    !labels.some((header) => headers.some((value) => value.toLowerCase() === header.toLowerCase()))
  ) {
    throw new Error(`${label} CSV must contain a ${labels.join(" or ")} column.`);
  }
  for (const requiredHeader of ["Clicks", "Impressions", "CTR", "Position"]) {
    if (!headers.some((value) => value.toLowerCase() === requiredHeader.toLowerCase())) {
      throw new Error(`${label} CSV must contain a ${requiredHeader} column.`);
    }
  }

  for (const record of records) {
    const dimension = labels
      .map((fieldName) => getCaseInsensitiveField(record, fieldName))
      .find((value) => value !== undefined);
    const clicks = getCaseInsensitiveField(record, "Clicks");
    const impressions = getCaseInsensitiveField(record, "Impressions");
    const ctr = getCaseInsensitiveField(record, "CTR");
    const position = getCaseInsensitiveField(record, "Position");
    if (
      dimension === undefined ||
      clicks === undefined ||
      impressions === undefined ||
      ctr === undefined ||
      position === undefined
    ) {
      throw new Error(
        `${label} CSV must contain ${labels.join(" or ")}, Clicks, Impressions, CTR, and Position columns.`
      );
    }
    if (String(dimension).trim() === "") {
      throw new Error(`${label} CSV row has an empty ${labels[0].toLowerCase()} dimension.`);
    }
    const parsedClicks = parseNonNegativeNumber(clicks, "Clicks");
    const parsedImpressions = parseNonNegativeNumber(impressions, "Impressions");
    parseCtrPercent(ctr, parsedImpressions);
    parsePositionValue(position, parsedImpressions);
    totalClicks += parsedClicks;
    totalImpressions += parsedImpressions;
  }
  return { rowCount: records.length, clicks: totalClicks, impressions: totalImpressions };
}

function isHealthyIndexedStatus(statusText) {
  return /^(?:submitted and indexed|indexed|page is indexed|url is on google)$/i.test(
    statusText.trim()
  );
}

function normalizeNonIndexedStatus(statusText) {
  return statusText.trim().replace(/^(?:page is not indexed|url is not on google):\s*/i, "");
}

function isHealthyPendingDiscoveryStatus(statusText) {
  return /^(?:discovered - currently not indexed|crawled - currently not indexed|url is unknown to google)$/i.test(
    normalizeNonIndexedStatus(statusText)
  );
}

function isAlternateCanonicalStatus(statusText) {
  return /^alternate page with proper canonical tag$/i.test(normalizeNonIndexedStatus(statusText));
}

function isHealthyAlternateAliasStatus(statusText, protocol) {
  if (protocol !== "http:" && protocol !== "https:") {
    return false;
  }
  if (isHealthyPendingDiscoveryStatus(statusText)) {
    return true;
  }
  if (isAlternateCanonicalStatus(statusText)) {
    return true;
  }
  return (
    protocol === "http:" && /^page with redirect$/i.test(normalizeNonIndexedStatus(statusText))
  );
}

function isHomepageCrawlDefect(statusText) {
  return [
    /^(?:not found \(404\)|404|soft 404)$/i,
    /^(?:server error(?: \((?:5xx|5\d\d)\))?|5\d\d)$/i,
    /^blocked by robots\.txt$/i,
    /^blocked due to (?:access forbidden(?: \(403\))?|unauthorized request(?: \(401\))?|other 4xx issue(?: \((?:4xx|4\d\d)\))?)$/i,
    /^(?:excluded by ['"‘’“”]noindex['"‘’“”] tag|noindex)$/i,
    /^(?:canonical mismatch|duplicate, google chose different canonical than user|duplicate without user-selected canonical|redirect error|page with redirect)$/i,
  ].some((pattern) => pattern.test(statusText.trim()));
}

function isNonIndexedStatus(statusText) {
  const prefix = /^(?:page is not indexed|url is not on google)(?::\s*(.*))?$/i.exec(
    statusText.trim()
  );
  if (prefix) {
    if (prefix[1] === undefined) {
      return true;
    }
    if (!prefix[1] || /^(?:page is not indexed|url is not on google)(?::|$)/i.test(prefix[1])) {
      return false;
    }
    statusText = prefix[1];
  }
  return (
    isHealthyPendingDiscoveryStatus(statusText) ||
    isAlternateCanonicalStatus(statusText) ||
    isHomepageCrawlDefect(statusText)
  );
}

function resolveSelectedCanonical(selectedCanonical, pageUrl) {
  if (selectedCanonical === "" || /^(?:n\/a|none)$/i.test(selectedCanonical)) {
    return "";
  }
  return /^inspected url$/i.test(selectedCanonical) ? pageUrl : selectedCanonical;
}

function resolveExpectedSitemapUrl(pathname, expectedSet) {
  const candidatePaths = [pathname];
  if (pathname === "/index.html") {
    candidatePaths.push("/");
  } else if (pathname.endsWith("/index.html")) {
    candidatePaths.push(pathname.slice(0, -"index.html".length));
  }
  if (!pathname.endsWith("/")) {
    candidatePaths.push(`${pathname}/`);
  }

  return (
    candidatePaths
      .map((candidatePath) => `${CANONICAL_ORIGIN}${candidatePath}`)
      .find((candidateUrl) => expectedSet.has(candidateUrl)) ?? null
  );
}

function summarizeHomepageInspection(rawInspection, capturedOn, errors, technicalDefects) {
  if (rawInspection === undefined) {
    return {
      provided: false,
      url: null,
      inspectedOn: null,
      indexed: null,
      status: null,
      googleSelectedCanonical: null,
    };
  }
  const inspection =
    rawInspection && typeof rawInspection === "object" && !Array.isArray(rawInspection)
      ? rawInspection
      : {};
  if (inspection !== rawInspection) {
    errors.push("Homepage URL Inspection must be an object when provided.");
  }

  const text = (value) => (typeof value === "string" ? value.trim() : "");
  const url = text(inspection.url);
  const inspectedOn = text(inspection.inspectedOn);
  const indexed = typeof inspection.indexed === "boolean" ? inspection.indexed : null;
  const status = text(inspection.status);
  const rawCanonical = text(inspection.googleSelectedCanonical);
  const unindexedInspectedUrl = indexed === false && /^inspected url$/i.test(rawCanonical);
  const canonical = unindexedInspectedUrl ? "" : resolveSelectedCanonical(rawCanonical, url);

  if (url !== `${CANONICAL_ORIGIN}/`) {
    errors.push(`Homepage URL Inspection must identify '${CANONICAL_ORIGIN}/'.`);
  }
  if (!isValidIsoDate(inspectedOn)) {
    errors.push(`Invalid homepage URL Inspection date: inspectedOn='${inspectedOn}'.`);
  } else if (isValidIsoDate(capturedOn) && inspectedOn > capturedOn) {
    errors.push(
      `Homepage URL Inspection date is after capture date: inspectedOn='${inspectedOn}', capturedOn='${capturedOn}'.`
    );
  }
  if (indexed === null) {
    errors.push("Homepage URL Inspection indexed must be a boolean.");
  }
  if (!status) {
    errors.push("Homepage URL Inspection status must be non-empty.");
  }
  if (status) {
    const indexedStatus = isHealthyIndexedStatus(status);
    const nonIndexedStatus = isNonIndexedStatus(status);
    const statusReason = normalizeNonIndexedStatus(status);
    if (
      (indexed === true && nonIndexedStatus) ||
      (indexed === false && indexedStatus) ||
      (statusReason !== status && isHealthyIndexedStatus(statusReason))
    ) {
      errors.push(`Homepage URL Inspection indexed value conflicts with status '${status}'.`);
    } else if (!indexedStatus && !nonIndexedStatus) {
      errors.push(`Homepage URL Inspection status is unrecognized: '${status}'.`);
    }
  }
  if (indexed === false && isHomepageCrawlDefect(normalizeNonIndexedStatus(status))) {
    technicalDefects.push(`Homepage URL Inspection reported a crawl/indexing defect: '${status}'.`);
  }
  if (
    inspection.googleSelectedCanonical !== undefined &&
    inspection.googleSelectedCanonical !== null &&
    typeof inspection.googleSelectedCanonical !== "string"
  ) {
    errors.push("Homepage URL Inspection googleSelectedCanonical must be a string when provided.");
  }
  if (indexed === true && !canonical) {
    errors.push("Indexed homepage URL Inspection must include googleSelectedCanonical.");
  }
  if (unindexedInspectedUrl) {
    errors.push(
      "Unindexed homepage URL Inspection must not use 'Inspected URL' as googleSelectedCanonical; provide an explicit Google-selected URL or omit it."
    );
  }
  if (canonical && canonical !== `${CANONICAL_ORIGIN}/`) {
    technicalDefects.push(`Homepage URL Inspection selected a non-canonical URL: '${canonical}'.`);
  }

  return {
    provided: true,
    url: url || null,
    inspectedOn: inspectedOn || null,
    indexed,
    status: status || null,
    googleSelectedCanonical: canonical || null,
  };
}

function parseIndexingCsvPages(csvText) {
  const records = parseCsvRecords(csvText);
  return records.map((record) => {
    const url = getCaseInsensitiveField(record, "URL");
    const status = getCaseInsensitiveField(record, "Status");
    if (!url || !status) {
      throw new Error("Indexing CSV must contain non-empty URL and Status columns.");
    }
    const rawIndexed = getCaseInsensitiveField(record, "Indexed");
    const googleSelectedCanonical = getCaseInsensitiveField(record, "GoogleCanonical") || "";
    const indexed =
      rawIndexed !== undefined
        ? /^(?:true|1|yes)$/i.test(rawIndexed)
        : isHealthyIndexedStatus(status);
    return { url, indexed, status, googleSelectedCanonical };
  });
}

async function loadRawSearchConsoleSnapshot(input, metadataOverride) {
  if (typeof input === "object" && input !== null && !Array.isArray(input)) {
    return input;
  }
  if (typeof input !== "string" || !input.trim()) {
    throw new Error("Search Console snapshot input must be a path or snapshot object.");
  }

  const resolvedPath = resolve(input);
  let rawText = null;
  let dirEntries = null;
  try {
    rawText = await readFile(resolvedPath, "utf8");
  } catch (error) {
    if (error && error.code === "EISDIR") {
      dirEntries = await readdir(resolvedPath);
    } else {
      throw new Error(`Search Console snapshot path does not exist: ${resolvedPath}`);
    }
  }

  if (dirEntries !== null) {
    const findFile = (names) => {
      const lowerNames = names.map((n) => n.toLowerCase());
      const match = dirEntries.find((entry) => lowerNames.includes(entry.toLowerCase()));
      return match ? join(resolvedPath, match) : null;
    };

    const metadataPath = findFile(["metadata.json"]);
    if (!metadataPath) {
      throw new Error(
        "Search Console export directory must contain metadata.json with property and sitemap status."
      );
    }
    const metadata = JSON.parse(await readFile(metadataPath, "utf8"));
    const perfCsvPath = findFile(["Dates.csv", "Performance.csv"]);
    if (!perfCsvPath && !metadata.performance) {
      throw new Error(
        "Search Console export directory must contain Dates.csv, Performance.csv, or metadata.performance."
      );
    }
    const perfCsvText = perfCsvPath ? await readFile(perfCsvPath, "utf8") : undefined;
    const queryCsvPath = findFile(["Queries.csv"]);
    const pageCsvPath = findFile(["Pages.csv"]);
    const queryCsvText = queryCsvPath ? await readFile(queryCsvPath, "utf8") : undefined;
    const pageCsvText = pageCsvPath ? await readFile(pageCsvPath, "utf8") : undefined;
    const indexingCsvPath = findFile(["Indexing.csv"]);
    const pages = indexingCsvPath
      ? parseIndexingCsvPages(await readFile(indexingCsvPath, "utf8"))
      : metadata.pages;
    return {
      ...metadata,
      ...(perfCsvText !== undefined ? { performanceCsv: perfCsvText } : {}),
      ...(queryCsvText !== undefined ? { queryPerformanceCsv: queryCsvText } : {}),
      ...(pageCsvText !== undefined ? { pagePerformanceCsv: pageCsvText } : {}),
      pages,
    };
  }

  if (resolvedPath.toLowerCase().endsWith(".csv")) {
    return {
      ...(metadataOverride || {}),
      performanceCsv: rawText,
    };
  }
  const parsedJson = JSON.parse(rawText);
  if (!parsedJson || typeof parsedJson !== "object" || Array.isArray(parsedJson)) {
    throw new Error("Search Console JSON snapshot must be a JSON object.");
  }
  return parsedJson;
}

export async function validateSearchConsoleSnapshot(input, options = {}) {
  const expectedSitemapUrls = options.expectedSitemapUrls || EXPECTED_CANONICAL_SITEMAP_URLS;
  const errors = [];
  const technicalDefects = [];

  let snapshot;
  try {
    snapshot = await loadRawSearchConsoleSnapshot(input, options.metadata);
  } catch (error) {
    return {
      ok: false,
      status: "failed",
      property: null,
      capturedOn: null,
      searchType: null,
      dateWindow: null,
      sitemap: null,
      performance: null,
      performanceCoverage: null,
      indexing: null,
      homepageInspection: null,
      technicalDefects: [],
      rankingClaimPermitted: false,
      limitations: [],
      errors: [error.message],
    };
  }

  const property = typeof snapshot.property === "string" ? snapshot.property.trim() : "";
  if (property !== CANONICAL_GSC_PROPERTY) {
    errors.push(
      `Expected Search Console property '${CANONICAL_GSC_PROPERTY}', received '${property || "<missing>"}'.`
    );
  }

  const capturedOn = typeof snapshot.capturedOn === "string" ? snapshot.capturedOn.trim() : "";
  if (!isValidIsoDate(capturedOn)) {
    errors.push(`Invalid Search Console capture date: capturedOn='${capturedOn}'.`);
  }

  const homepageInspection = summarizeHomepageInspection(
    snapshot.homepageInspection,
    capturedOn,
    errors,
    technicalDefects
  );

  const searchType = typeof snapshot.searchType === "string" ? snapshot.searchType.trim() : "";
  if (searchType.toLowerCase() !== "web") {
    errors.push(
      `Expected Search Console searchType 'Web', received '${searchType || "<missing>"}'.`
    );
  }

  let metrics = null;
  let derivedStartDate = null;
  let derivedEndDate = null;
  try {
    if (typeof snapshot.performanceCsv === "string") {
      const parsedCsv = summarizePerformanceCsv(snapshot.performanceCsv);
      metrics = parsedCsv.metrics;
      derivedStartDate = parsedCsv.derivedStartDate;
      derivedEndDate = parsedCsv.derivedEndDate;
    } else if (snapshot.performance && typeof snapshot.performance === "object") {
      const clicks = parseNonNegativeNumber(snapshot.performance.clicks, "Clicks");
      const impressions = parseNonNegativeNumber(snapshot.performance.impressions, "Impressions");
      const ctrPercent =
        snapshot.performance.ctr !== undefined
          ? parseCtrPercent(snapshot.performance.ctr, impressions)
          : impressions > 0
            ? Number(((clicks / impressions) * 100).toFixed(4))
            : 0;
      const averagePosition = parsePositionValue(snapshot.performance.position, impressions);
      metrics = { clicks, impressions, ctrPercent, averagePosition, rowCount: 1 };
    } else {
      errors.push("Snapshot must include performance metrics or performanceCsv.");
    }
  } catch (error) {
    errors.push(error.message);
  }

  const startDate = snapshot.startDate || derivedStartDate || "";
  const endDate = snapshot.endDate || derivedEndDate || "";
  if (!isValidIsoDate(startDate) || !isValidIsoDate(endDate) || startDate > endDate) {
    errors.push(
      `Invalid Search Console date window: startDate='${startDate}', endDate='${endDate}'.`
    );
  } else {
    if (derivedStartDate && (derivedStartDate < startDate || derivedEndDate > endDate)) {
      errors.push(
        `Performance CSV dates (${derivedStartDate}..${derivedEndDate}) fall outside declared window (${startDate}..${endDate}).`
      );
    }
    if (isValidIsoDate(capturedOn) && endDate > capturedOn) {
      errors.push(
        `Search Console date window ends after capture date: endDate='${endDate}', capturedOn='${capturedOn}'.`
      );
    }
  }

  const sitemapUrl = typeof snapshot.sitemapUrl === "string" ? snapshot.sitemapUrl.trim() : "";
  const sitemapStatus =
    typeof snapshot.sitemapStatus === "string" ? snapshot.sitemapStatus.trim() : "";
  let sitemapDiscoveredPages = null;
  try {
    sitemapDiscoveredPages = parseNonNegativeInteger(
      snapshot.sitemapDiscoveredPages,
      "Sitemap discovered pages"
    );
    if (sitemapDiscoveredPages !== expectedSitemapUrls.length) {
      errors.push(
        `Expected sitemapDiscoveredPages '${expectedSitemapUrls.length}', received '${sitemapDiscoveredPages}'.`
      );
    }
  } catch (error) {
    errors.push(error.message);
  }
  if (sitemapUrl !== CANONICAL_SITEMAP_INDEX_URL) {
    errors.push(
      `Expected sitemapUrl '${CANONICAL_SITEMAP_INDEX_URL}', received '${sitemapUrl || "<missing>"}'.`
    );
  }
  if (sitemapStatus.toLowerCase() !== "success") {
    errors.push(`Expected sitemapStatus 'Success', received '${sitemapStatus || "<missing>"}'.`);
  }

  const metadataCoverage = snapshot.performanceCoverage;
  const performanceCoverage = {};
  const coverageMetricSummaries = [];
  for (const [key, label, csvField, labels, metadataField] of [
    [
      "queries",
      "Queries",
      "queryPerformanceCsv",
      ["Top queries", "Query", "Queries"],
      "queryRowCount",
    ],
    ["pages", "Pages", "pagePerformanceCsv", ["Top pages", "Page", "Pages"], "pageRowCount"],
  ]) {
    let csvRowCount = null;
    if (typeof snapshot[csvField] === "string") {
      try {
        const summary = summarizePerformanceCoverageCsv(snapshot[csvField], labels, label);
        csvRowCount = summary.rowCount;
        coverageMetricSummaries.push({ key, label, ...summary });
      } catch (error) {
        errors.push(error.message);
      }
    }

    let metadataRowCount = null;
    if (
      metadataCoverage &&
      typeof metadataCoverage === "object" &&
      metadataCoverage[metadataField] !== undefined
    ) {
      try {
        metadataRowCount = parseNonNegativeInteger(
          metadataCoverage[metadataField],
          `${label} row count`
        );
      } catch (error) {
        errors.push(error.message);
      }
    }

    if (csvRowCount !== null && metadataRowCount !== null && csvRowCount !== metadataRowCount) {
      errors.push(
        `${label} row count mismatch: ${csvField} has '${csvRowCount}', metadata has '${metadataRowCount}'.`
      );
    }
    const rowCount = csvRowCount ?? metadataRowCount;
    if (rowCount === null) {
      errors.push(`Snapshot must include ${label}.csv or performanceCoverage.${metadataField}.`);
    } else {
      performanceCoverage[key] = {
        rowCount,
        source: csvRowCount !== null ? `${label}.csv` : "metadata",
      };
    }
  }

  if (metrics) {
    for (const summary of coverageMetricSummaries) {
      if (metrics.clicks === 0 && summary.clicks > 0) {
        errors.push(
          `${summary.label}.csv reports positive clicks while aggregate Search Performance clicks are zero.`
        );
      }
      if (metrics.impressions === 0 && summary.impressions > 0) {
        errors.push(
          `${summary.label}.csv reports positive impressions while aggregate Search Performance impressions are zero.`
        );
      }
    }
  }

  const indexedUrls = [];
  const unindexedUrls = [];
  const missingCanonicalUrls = [];
  let additionalIndexedCount = 0;
  const expectedSet = new Set(expectedSitemapUrls);

  if (!Array.isArray(snapshot.pages) || snapshot.pages.length === 0) {
    errors.push("Snapshot must include a non-empty pages indexing array or Indexing.csv.");
  } else {
    const seenUrls = new Set();
    for (const page of snapshot.pages) {
      const pageUrl = typeof page?.url === "string" ? page.url.trim() : "";
      if (!pageUrl) {
        errors.push("Indexing page entry is missing a URL.");
        continue;
      }
      if (seenUrls.has(pageUrl)) {
        errors.push(`Duplicate indexing page entry for URL: ${pageUrl}`);
        continue;
      }
      seenUrls.add(pageUrl);

      const isIndexed = Boolean(page.indexed);
      const statusText = typeof page.status === "string" ? page.status.trim() : "";
      const selectedCanonical =
        typeof page.googleSelectedCanonical === "string" ? page.googleSelectedCanonical.trim() : "";

      if (expectedSet.has(pageUrl)) {
        if (isIndexed) {
          indexedUrls.push(pageUrl);
        } else {
          unindexedUrls.push(pageUrl);
        }
        const resolvedCanonical = resolveSelectedCanonical(selectedCanonical, pageUrl);
        const canonicalConflict = resolvedCanonical !== "" && resolvedCanonical !== pageUrl;
        const healthyStatus = isIndexed
          ? isHealthyIndexedStatus(statusText)
          : isHealthyPendingDiscoveryStatus(statusText);
        if (!healthyStatus || canonicalConflict) {
          const canonicalDetail = canonicalConflict
            ? ` (googleSelectedCanonical=${selectedCanonical})`
            : "";
          technicalDefects.push(
            `${pageUrl}: ${statusText || "missing indexing status"}${canonicalDetail}`
          );
        }
      } else if (isIndexed) {
        let parsedUrl;
        try {
          parsedUrl = new URL(pageUrl);
        } catch {
          errors.push(`Invalid indexed page URL: ${pageUrl}`);
          continue;
        }
        const expectedCanonical = resolveExpectedSitemapUrl(parsedUrl.pathname, expectedSet);
        if (APPROVED_SITE_HOSTS.has(parsedUrl.hostname.toLowerCase()) && expectedCanonical) {
          technicalDefects.push(`Non-canonical sitemap URL is indexed: ${pageUrl}`);
        } else {
          additionalIndexedCount++;
        }
      } else {
        let parsedAlias = null;
        try {
          parsedAlias = new URL(pageUrl);
        } catch {
          parsedAlias = null;
        }
        const expectedAliasCanonical =
          parsedAlias && APPROVED_SITE_HOSTS.has(parsedAlias.hostname.toLowerCase())
            ? `${CANONICAL_ORIGIN}${parsedAlias.pathname}`
            : null;
        if (expectedAliasCanonical && expectedSet.has(expectedAliasCanonical)) {
          if (!isHealthyAlternateAliasStatus(statusText, parsedAlias.protocol)) {
            technicalDefects.push(
              `Alternate-host route ${pageUrl} failed crawl/indexing check: ${statusText || "missing indexing status"}`
            );
          }
          const resolvedAliasCanonical = resolveSelectedCanonical(selectedCanonical, pageUrl);
          if (resolvedAliasCanonical !== "" && resolvedAliasCanonical !== expectedAliasCanonical) {
            technicalDefects.push(
              `Canonical mismatch on alternate host ${pageUrl}: expected '${expectedAliasCanonical}', received '${selectedCanonical}'`
            );
          }
        } else if (/\b5\d\d\b|server error/i.test(statusText)) {
          technicalDefects.push(`Server crawl error on ${pageUrl}: ${statusText}`);
        }
      }
    }

    for (const expectedUrl of expectedSitemapUrls) {
      if (!seenUrls.has(expectedUrl)) {
        missingCanonicalUrls.push(expectedUrl);
        errors.push(`Indexing snapshot is missing canonical sitemap URL: ${expectedUrl}`);
      }
    }
  }

  const hasFailures = errors.length > 0 || technicalDefects.length > 0;
  const status = hasFailures
    ? "failed"
    : metrics.impressions < MIN_EVIDENCE_IMPRESSIONS
      ? "insufficient-evidence"
      : "baseline-recorded";

  const limitations = [];
  if (!hasFailures && metrics.impressions < MIN_EVIDENCE_IMPRESSIONS) {
    limitations.push(
      `Impressions (${metrics.impressions}) are below the ${MIN_EVIDENCE_IMPRESSIONS}-impression threshold; classified as insufficient-evidence (not failure) with no traffic or ranking claims.`
    );
  }
  if (!hasFailures && unindexedUrls.length > 0) {
    limitations.push(
      `${unindexedUrls.length} of ${expectedSitemapUrls.length} canonical sitemap URLs remain pending indexing with zero technical crawl or canonical defects.`
    );
  }
  if (!homepageInspection.provided) {
    limitations.push(
      "Homepage URL Inspection evidence is missing; do not claim discoverability without a dated owner inspection."
    );
  } else if (homepageInspection.indexed === false) {
    limitations.push(
      "The homepage was not indexed in the supplied URL Inspection; do not claim discoverability. If it is not indexable or an actionable defect is identified, link and resolve a scoped issue."
    );
  }
  limitations.push(
    "Query and page row counts describe captured export-table coverage, not the complete Search Console query/page universe."
  );
  limitations.push(
    "Search Console metrics are diagnostic search-visibility telemetry, not a public ranking claim or CrUX field Core Web Vitals measurement."
  );

  return {
    ok: !hasFailures,
    status,
    property: property || null,
    capturedOn: capturedOn || null,
    searchType: searchType || null,
    dateWindow: { startDate: startDate || null, endDate: endDate || null },
    sitemap: {
      url: sitemapUrl || null,
      status: sitemapStatus || null,
      discoveredPages: sitemapDiscoveredPages,
      expectedCanonicalCount: expectedSitemapUrls.length,
    },
    performance: metrics,
    performanceCoverage,
    indexing: {
      indexedCanonicalCount: indexedUrls.length,
      unindexedCanonicalCount: unindexedUrls.length,
      additionalIndexedCount,
      indexedUrls,
      unindexedUrls,
      missingCanonicalUrls,
    },
    homepageInspection,
    technicalDefects,
    rankingClaimPermitted: false,
    limitations,
    errors,
  };
}

export async function runMeasurementCli(
  argv = process.argv.slice(2),
  { log = console.log, measure = runMeasurement } = {}
) {
  if (argv.length === 0) {
    await measure();
    return 0;
  }
  if (argv.length === 2 && argv[0] === "--audit-seo-dist") {
    const report = await auditBuiltSeoBaseline(argv[1]);
    log(JSON.stringify(report, null, 2));
    return report.ok ? 0 : 1;
  }
  if (argv.length === 2 && argv[0] === "--validate-gsc-export") {
    const report = await validateSearchConsoleSnapshot(argv[1]);
    log(JSON.stringify(report, null, 2));
    return report.ok ? 0 : 1;
  }
  throw new Error(
    "Usage: node www/scripts/measure-local-performance.mjs [--audit-seo-dist <dist-dir> | --validate-gsc-export <json-or-csv-dir>]"
  );
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  runMeasurementCli()
    .then((code) => {
      if (code !== 0) process.exitCode = code;
    })
    .catch((error) => {
      console.error(error);
      process.exitCode = 1;
    });
}
