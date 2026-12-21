import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { EventEmitter } from "node:events";
import { mkdtemp, mkdir, rm, stat, writeFile } from "node:fs/promises";
import { createServer, get } from "node:http";
import { tmpdir } from "node:os";
import { join, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { PassThrough, Writable } from "node:stream";
import test from "node:test";
import {
  auditBuiltSeoBaseline,
  CANONICAL_GSC_PROPERTY,
  CANONICAL_SITEMAP_INDEX_URL,
  cleanupMeasurementResources,
  createMeasurementConnection,
  CSS_ROUTE_BUDGET_BYTES,
  EXPECTED_CANONICAL_SITEMAP_URLS,
  extractPerformanceMetrics,
  FONT_ROUTE_BUDGET_BYTES,
  HTML_ROUTE_BUDGET_BYTES,
  IMAGE_ROUTE_BUDGET_BYTES,
  INITIAL_TRANSFER_BUDGET_BYTES,
  installPerformanceObservers,
  JS_ROUTE_BUDGET_BYTES,
  listenMeasurementServer,
  MIN_EVIDENCE_IMPRESSIONS,
  navigateMeasurementPage,
  parseCsvRecords,
  runMeasurement,
  runMeasurementCli,
  runMeasurementLifecycle,
  validateSearchConsoleSnapshot,
} from "../scripts/measure-local-performance.mjs";
import {
  browserEgressIsolationAcknowledgement,
  requireBrowserEgressIsolationAcknowledgement,
} from "./browser-egress-isolation.mjs";

test("BrowserEgressIsolation_RequiresExplicitAcknowledgement", () => {
  for (const value of [undefined, "", "0", "true", " 1", "1 "]) {
    assert.throws(
      () =>
        requireBrowserEgressIsolationAcknowledgement({
          [browserEgressIsolationAcknowledgement]: value,
        }),
      /independently enforced external egress isolation is required.*acknowledgment does not verify or create isolation/
    );
  }
  assert.doesNotThrow(() =>
    requireBrowserEgressIsolationAcknowledgement({
      [browserEgressIsolationAcknowledgement]: "1",
    })
  );
});

test("BrowserEgressIsolation_StopsBrowserEntrypointsBeforeBuildOrLaunch", () => {
  const edgePath = resolve("edge-must-not-be-checked-for-egress-gate.exe");
  const env = { ...process.env, EDGE_PATH: edgePath };
  delete env[browserEgressIsolationAcknowledgement];
  delete env.NODE_TEST_CONTEXT;
  for (const [entrypoint, pattern] of [
    ["./measure-local-performance.browser.mjs", "real-browser coverage prototype"],
    ["./404-layout.browser.mjs", "404 layout is stable across delayed consent"],
  ]) {
    const result = spawnSync(
      process.execPath,
      [
        "--test",
        `--test-name-pattern=${pattern}`,
        fileURLToPath(new URL(entrypoint, import.meta.url)),
      ],
      { encoding: "utf8", env, timeout: 10000 }
    );
    const output = `${result.stdout ?? ""}${result.stderr ?? ""}`;
    assert.equal(result.status, 1, `${entrypoint}: ${output}`);
    assert.match(output, /independently enforced external egress isolation is required/);
    assert.ok(
      !output.includes(edgePath),
      `${entrypoint} must not check or launch Edge before the gate`
    );
    assert.ok(
      !output.includes("Fresh site build failed"),
      `${entrypoint} must not build before the gate`
    );
  }
});

function requestLocal(url) {
  return new Promise((resolveResponse, reject) => {
    get(url, (response) => {
      const chunks = [];
      response.on("data", (chunk) => chunks.push(chunk));
      response.on("end", () =>
        resolveResponse({
          status: response.statusCode,
          type: response.headers["content-type"],
          body: Buffer.concat(chunks).toString(),
        })
      );
      response.on("error", reject);
    }).on("error", reject);
  });
}

function fakeMeasurementBrowser({
  runtimeEvaluation = {
    result: {
      value: {
        lcp: 12,
        fcp: 10,
        cls: 0,
        ttfb: 8,
        shifts: [],
        resources: [{ name: "http://127.0.0.1/app.js", transferSize: 24 }],
        documentTransfer: 128,
      },
    },
  },
} = {}) {
  const child = childProcessStub();
  const output = new PassThrough();
  const calls = [];
  let context = 0;
  let requestCheck;
  const respond = (message) => output.write(`${JSON.stringify(message)}\0`);
  const input = new Writable({
    write(chunk, _encoding, callback) {
      const message = JSON.parse(chunk.toString().slice(0, -1));
      calls.push(message);
      if (message.method === "Target.createBrowserContext") context++;
      const results = {
        "Browser.getVersion": { product: "FakeBrowser", protocolVersion: "1.3" },
        "Target.createBrowserContext": { browserContextId: `context-${context}` },
        "Target.createTarget": { targetId: "target" },
        "Target.attachToTarget": { sessionId: `session-${context}` },
        "Runtime.evaluate": runtimeEvaluation,
      };
      if (message.method === "Page.navigate" && !requestCheck) {
        const base = new URL(message.params.url).origin;
        requestCheck = Promise.all(
          [
            "/",
            "/privacy/",
            "/404.html",
            "/app.js",
            "/style.css",
            "/image.png",
            "/data.bin",
            "/missing",
          ].map((path) => requestLocal(`${base}${path}`))
        );
        respond({
          sessionId: message.sessionId,
          method: "Fetch.requestPaused",
          params: { request: { url: `${base}/app.js` }, requestId: "local" },
        });
        respond({
          sessionId: message.sessionId,
          method: "Fetch.requestPaused",
          params: { request: { url: "https://example.invalid/" }, requestId: "external" },
        });
      }
      queueMicrotask(() => {
        respond({ id: message.id, result: results[message.method] ?? {} });
        if (message.method === "Page.navigate") {
          respond({ sessionId: message.sessionId, method: "Page.loadEventFired", params: {} });
        }
      });
      callback();
    },
  });
  child.stderr = { resume() {} };
  child.stdio = [null, null, child.stderr, input, output];
  child.kill = () => {
    child.killCalls++;
    queueMicrotask(() => {
      child.exitCode = 0;
      child.emit("exit", 0);
    });
    return true;
  };
  return {
    child,
    calls,
    requests: () => requestCheck,
    dispose: () => {
      input.destroy();
      output.destroy();
    },
  };
}

for (const scenario of [
  {
    name: "MeasurementRun_CollectsAllSamplesAndBlocksExternalRequests",
  },
  {
    name: "MeasurementRun_RelativeRootServesFiles",
    rootStyle: "relative",
  },
  {
    name: "MeasurementRun_TrailingSeparatorRootServesFiles",
    rootStyle: "trailing-separator",
  },
  {
    name: "MeasurementRun_MissingMetricsFailsAndCleansUp",
    error: true,
    runtimeEvaluation: { result: { value: {} } },
  },
  {
    name: "MeasurementRun_MissingFcpWithOtherMetricsFailsAndCleansUp",
    error: true,
    expectedDetail: /"fcp":null/,
    runtimeEvaluation: {
      result: { value: { lcp: 12, fcp: null, cls: 0 } },
    },
  },
  {
    name: "MeasurementRun_ExceptionDetailsWithValidMetricsFailsAndCleansUp",
    error: true,
    expectedDetail: /exceptionDetails/,
    runtimeEvaluation: {
      result: { value: { lcp: 12, fcp: 10, cls: 0 } },
      exceptionDetails: {
        text: "Uncaught",
        exception: { description: "fixture evaluation error" },
      },
    },
  },
]) {
  test(scenario.name, { timeout: 5000 }, async () => {
    const directory = await mkdtemp(join(tmpdir(), "jamula-performance-test-"));
    const root = join(directory, "dist");
    const measurementRoot =
      scenario.rootStyle === "relative"
        ? relative(process.cwd(), root)
        : scenario.rootStyle === "trailing-separator"
          ? `${root}${sep}`
          : root;
    const profile = join(directory, "profile");
    const fake = fakeMeasurementBrowser({
      runtimeEvaluation: scenario.runtimeEvaluation,
    });
    const logs = [];
    let pauses = 0;
    try {
      await mkdir(join(root, "privacy"), { recursive: true });
      await mkdir(profile);
      for (const [file, body] of [
        ["index.html", "home"],
        ["privacy/index.html", "privacy"],
        ["404.html", "not found page"],
        ["app.js", "script"],
        ["style.css", "style"],
        ["image.png", "png"],
        ["data.bin", "data"],
      ])
        await writeFile(join(root, file), body);
      const run = runMeasurement({
        root: measurementRoot,
        createProfile: async () => profile,
        spawnBrowser: (executable, args, options) => {
          assert.ok(executable);
          assert.ok(args.includes("--remote-debugging-pipe"));
          assert.ok(args.includes("--proxy-server=127.0.0.1:9"));
          assert.deepEqual(options.stdio, ["ignore", "ignore", "pipe", "pipe", "pipe"]);
          return fake.child;
        },
        delay: async (milliseconds) => {
          assert.equal(milliseconds, 3000);
          pauses++;
          await fake.requests();
        },
        log: (line) => logs.push(JSON.parse(line)),
      });
      if (scenario.error) {
        await assert.rejects(run, (error) => {
          assert.match(error.message, /Missing measurements/);
          if (scenario.expectedDetail) assert.match(error.message, scenario.expectedDetail);
          return true;
        });
      } else await run;
      const responses = await fake.requests();
      assert.deepEqual(
        responses.map(({ status, type, body }) => [status, type, body]),
        [
          [200, "text/html; charset=utf-8", "home"],
          [200, "text/html; charset=utf-8", "privacy"],
          [200, "text/html; charset=utf-8", "not found page"],
          [200, "text/javascript", "script"],
          [200, "text/css", "style"],
          [200, "image/png", "png"],
          [200, "application/octet-stream", "data"],
          [404, undefined, ""],
        ]
      );
      assert.equal(logs[0].browser, "FakeBrowser");
      assert.equal(fake.child.killCalls, 1);
      await assert.rejects(stat(profile), { code: "ENOENT" });
      assert.deepEqual(
        fake.calls
          .filter((call) => call.method.startsWith("Fetch.") && call.method !== "Fetch.enable")
          .map((call) => [call.method, call.params.requestId]),
        [
          ["Fetch.continueRequest", "local"],
          ["Fetch.failRequest", "external"],
        ]
      );
      if (!scenario.error) {
        assert.equal(pauses, 30);
        assert.equal(logs.length, 31);
        assert.equal(logs[1].externalRequests, 1);
        assert.deepEqual(
          {
            lcp: logs[1].lcp,
            fcp: logs[1].fcp,
            cls: logs[1].cls,
            ttfb: logs[1].ttfb,
            shifts: logs[1].shifts,
            resources: logs[1].resources,
            documentTransfer: logs[1].documentTransfer,
          },
          {
            lcp: 12,
            fcp: 10,
            cls: 0,
            ttfb: 8,
            shifts: [],
            resources: [{ name: "http://127.0.0.1/app.js", transferSize: 24 }],
            documentTransfer: 128,
          }
        );
        assert.deepEqual(
          logs.slice(1).map(({ device, route, run }) => [device, route, run]),
          ["desktop", "mobile"].flatMap((device) =>
            ["/", "/privacy/", "/404.html"].flatMap((route) =>
              [1, 2, 3, 4, 5].map((run) => [device, route, run])
            )
          )
        );
        assert.equal(
          fake.calls.filter((call) => call.method === "Target.disposeBrowserContext").length,
          30
        );
      }
    } finally {
      fake.dispose();
      await rm(directory, { recursive: true, force: true });
    }
  });
}

for (const { name, cleanupFails } of [
  {
    name: "MeasurementStartup_BindErrorRemovesProfileAndPreservesOriginalError",
    cleanupFails: false,
  },
  { name: "MeasurementStartup_BindAndCleanupErrorsPreserveOriginalCause", cleanupFails: true },
]) {
  test(name, { timeout: 5000 }, async () => {
    const occupied = createServer();
    const server = createServer();
    const listeningListeners = server.listeners("listening");
    const resources = { server };
    const cleanupError = new Error("profile cleanup reporting failed");
    let startupError;
    let reachedMeasurement = false;
    let removedProfile;
    const observeError = (error) => {
      startupError = error;
    };
    server.on("error", observeError);

    try {
      await listenMeasurementServer(occupied);
      const port = occupied.address().port;
      await assert.rejects(
        runMeasurementLifecycle(
          async (created) => {
            created.profile = await mkdtemp(resolve(".performance-startup-test-"));
            await listenMeasurementServer(server, port);
            reachedMeasurement = true;
          },
          resources,
          {
            removeProfile: async (profile, options) => {
              assert.deepEqual(options, { recursive: true, force: true });
              await rm(profile, options);
              removedProfile = profile;
              if (cleanupFails) throw cleanupError;
            },
          }
        ),
        (error) => {
          assert.equal(startupError.code, "EADDRINUSE");
          assert.equal(startupError.address, "127.0.0.1");
          assert.equal(startupError.port, port);
          if (cleanupFails) {
            assert.ok(error instanceof AggregateError);
            assert.equal(error.cause, startupError);
            assert.equal(error.errors.length, 2);
            assert.equal(error.errors[0], startupError);
            assert.equal(error.errors[1].cause, cleanupError);
          } else {
            assert.equal(error, startupError);
          }
          return true;
        }
      );

      assert.equal(reachedMeasurement, false);
      assert.equal(removedProfile, resources.profile);
      await assert.rejects(stat(resources.profile), { code: "ENOENT" });
      assert.equal(server.listening, false);
      assert.equal(server.address(), null);
      assert.equal(occupied.listening, true);
      assert.deepEqual(server.listeners("listening"), listeningListeners);
      assert.deepEqual(server.listeners("error"), [observeError]);

      // A failed bind owns no listening socket; the same server remains reusable.
      await listenMeasurementServer(server);
      assert.equal(server.listening, true);
    } finally {
      await cleanupMeasurementResources({ server, profile: resources.profile });
      await cleanupMeasurementResources({ server: occupied });
      server.removeListener("error", observeError);
    }
  });
}

test("MeasurementStartup_ListeningWinsAndLifecycleClosesServer", { timeout: 5000 }, async () => {
  const server = createServer();
  const listeningListeners = server.listeners("listening");
  const resources = { server };
  let closeEvents = 0;
  server.on("close", () => closeEvents++);
  try {
    const result = await runMeasurementLifecycle(async (created) => {
      created.profile = await mkdtemp(resolve(".performance-startup-test-"));
      await listenMeasurementServer(server);
      assert.equal(server.listening, true);
      assert.equal(server.address().address, "127.0.0.1");
      assert.equal(server.listenerCount("error"), 0);
      assert.deepEqual(server.listeners("listening"), listeningListeners);
      return "started";
    }, resources);

    assert.equal(result, "started");
    assert.equal(closeEvents, 1);
    assert.equal(server.listening, false);
    assert.equal(server.address(), null);
    await assert.rejects(stat(resources.profile), { code: "ENOENT" });
  } finally {
    await cleanupMeasurementResources(resources);
  }
});

test(
  "MeasurementStartup_SynchronousListenErrorRemovesListenersAndProfile",
  { timeout: 5000 },
  async () => {
    const server = createServer();
    const listeningListeners = server.listeners("listening");
    const resources = { server };
    let startupError;
    try {
      await assert.rejects(
        runMeasurementLifecycle(async (created) => {
          created.profile = await mkdtemp(resolve(".performance-startup-test-"));
          try {
            await listenMeasurementServer(server, -1);
          } catch (error) {
            startupError = error;
            throw error;
          }
        }, resources),
        (error) => {
          assert.equal(error, startupError);
          assert.equal(error.code, "ERR_SOCKET_BAD_PORT");
          return true;
        }
      );
      assert.equal(server.listening, false);
      assert.equal(server.address(), null);
      assert.equal(server.listenerCount("error"), 0);
      assert.deepEqual(server.listeners("listening"), listeningListeners);
      await assert.rejects(stat(resources.profile), { code: "ENOENT" });
    } finally {
      await cleanupMeasurementResources(resources);
    }
  }
);

function childProcessStub() {
  const child = new EventEmitter();
  child.exitCode = null;
  child.signalCode = null;
  child.killCalls = 0;
  child.kill = () => {
    child.killCalls++;
    return true;
  };
  return child;
}

function serverStub(actions, { closeError } = {}) {
  return {
    listening: true,
    close(callback) {
      actions.push("server.close");
      this.listening = false;
      callback(closeError);
    },
  };
}

function immediateDeadline(expectedMs) {
  return {
    scheduleTimeout(callback, milliseconds) {
      assert.equal(milliseconds, expectedMs);
      queueMicrotask(callback);
      return { milliseconds };
    },
    cancelTimeout() {},
  };
}

function deferredDeadline(expectedMs) {
  return {
    scheduleTimeout(callback, milliseconds) {
      assert.equal(milliseconds, expectedMs);
      return { callback, milliseconds };
    },
    cancelTimeout() {},
  };
}

function controlledMeasurementDeadline() {
  const active = new Set();
  return {
    active,
    scheduleTimeout(callback, milliseconds) {
      assert.equal(milliseconds, 15000);
      const timer = { callback };
      active.add(timer);
      return timer;
    },
    cancelTimeout(timer) {
      active.delete(timer);
    },
  };
}

for (const { name, failureMode } of [
  { name: "MeasurementPipe_WriteEpipeRejectsRequestsAndCleansResources", failureMode: "write" },
  { name: "MeasurementPipe_ReadErrorRejectsRequestsAndCleansResources", failureMode: "read" },
  {
    name: "MeasurementPipe_SynchronousWriteErrorClearsRequestAndCleansResources",
    failureMode: "throw",
  },
]) {
  test(name, { timeout: 5000 }, async () => {
    const actions = [];
    const child = childProcessStub();
    const pipeError = Object.assign(new Error("debugging pipe failed"), { code: "EPIPE" });
    const input = new Writable({
      write(_chunk, _encoding, callback) {
        if (failureMode === "write") queueMicrotask(() => callback(pipeError));
        else callback();
      },
    });
    const output = new PassThrough();
    child.stderr = { resume() {} };
    child.stdio = [null, null, child.stderr, input, output];
    child.kill = () => {
      child.killCalls++;
      actions.push("browser.kill");
      setImmediate(() => {
        child.exitCode = 0;
        actions.push("browser.exit");
        child.emit("exit", 0, null);
      });
      return true;
    };
    if (failureMode === "throw")
      input.write = () => {
        throw pipeError;
      };
    const timers = controlledMeasurementDeadline();
    const { send } = createMeasurementConnection(child, timers);

    try {
      await assert.rejects(
        runMeasurementLifecycle(
          async () => {
            const requests = Promise.all([send("Browser.getVersion"), send("Page.enable")]);
            if (failureMode === "read") queueMicrotask(() => output.destroy(pipeError));
            await requests;
          },
          { browser: child, server: serverStub(actions), profile: "pipe-failure-profile" },
          {
            exitTimeoutMs: 41,
            ...deferredDeadline(41),
            removeProfile: async (profile) => {
              assert.equal(profile, "pipe-failure-profile");
              actions.push("profile.remove");
            },
          }
        ),
        (error) => error === pipeError
      );
      assert.equal(child.killCalls, 1);
      assert.deepEqual(actions, ["browser.kill", "browser.exit", "server.close", "profile.remove"]);
      assert.equal(timers.active.size, 0);
      await assert.rejects(send("Browser.getVersion"), (error) => error === pipeError);
      assert.equal(timers.active.size, 0);
    } finally {
      input.destroy();
      output.destroy();
    }
  });
}

test("MeasurementPipe_ResponseResolvesRequestAndClearsDeadline", async () => {
  const child = childProcessStub();
  const input = new PassThrough();
  const output = new PassThrough();
  child.stderr = { resume() {} };
  child.stdio = [null, null, child.stderr, input, output];
  const timers = controlledMeasurementDeadline();
  const { send } = createMeasurementConnection(child, timers);
  try {
    const response = send("Page.enable", {}, "session");
    assert.equal(
      input.read().toString(),
      '{"id":1,"method":"Page.enable","params":{},"sessionId":"session"}\0'
    );
    output.write('{"id":1,"result":{"enabled":true}}');
    assert.equal(timers.active.size, 1);
    output.write("\0");
    assert.deepEqual(await response, { enabled: true });
    assert.equal(timers.active.size, 0);
  } finally {
    input.destroy();
    output.destroy();
  }
});

test("MeasurementPipe_EventDispatchesSplitFramedEventToSessionHandler", () => {
  const child = childProcessStub();
  const input = new PassThrough();
  const output = new PassThrough();
  child.stderr = { resume() {} };
  child.stdio = [null, null, child.stderr, input, output];
  const { eventHandlers } = createMeasurementConnection(child);
  const received = [];
  eventHandlers.set("session-7:Page.loadEventFired", (params) => received.push(params));

  try {
    const event =
      '{"sessionId":"session-7","method":"Page.loadEventFired","params":{"frameId":"frame-7"}}\0';
    output.write(event.slice(0, 37));
    assert.deepEqual(received, []);
    output.write(event.slice(37));

    assert.deepEqual(received, [{ frameId: "frame-7" }]);
  } finally {
    input.destroy();
    output.destroy();
  }
});

test("MeasurementPipe_ProtocolErrorRejectsRequestAndClearsDeadline", async () => {
  const child = childProcessStub();
  const input = new PassThrough();
  const output = new PassThrough();
  child.stderr = { resume() {} };
  child.stdio = [null, null, child.stderr, input, output];
  const timers = controlledMeasurementDeadline();
  const { send } = createMeasurementConnection(child, timers);
  try {
    const response = send("Page.enable");
    assert.equal(input.read().toString(), '{"id":1,"method":"Page.enable","params":{}}\0');
    assert.equal(timers.active.size, 1);
    output.write('{"id":1,"error":{"code":-32000,"message":"Cannot enable"}}\0');

    await assert.rejects(response, {
      message: '{"code":-32000,"message":"Cannot enable"}',
    });
    assert.equal(timers.active.size, 0);
  } finally {
    input.destroy();
    output.destroy();
  }
});

test("MeasurementPipe_RequestDeadlineRejectsAndIgnoresLateResponse", async () => {
  const child = childProcessStub();
  const input = new PassThrough();
  const output = new PassThrough();
  child.stderr = { resume() {} };
  child.stdio = [null, null, child.stderr, input, output];
  const timers = controlledMeasurementDeadline();
  const { send } = createMeasurementConnection(child, timers);
  try {
    const request = send("Page.enable");
    const [timer] = timers.active;
    timer.callback();
    timers.active.delete(timer);
    await assert.rejects(request, { message: "CDP timeout: Page.enable" });
    output.write('{"id":1,"result":{}}\0');
    assert.equal(timers.active.size, 0);
  } finally {
    input.destroy();
    output.destroy();
  }
});

for (const { name, navigationFailure } of [
  {
    name: "MeasurementLoad_NavigationRejectionCancelsDeadlineAndListener",
    navigationFailure: "reject",
  },
  {
    name: "MeasurementLoad_NavigationErrorTextCancelsDeadlineAndListener",
    navigationFailure: "errorText",
  },
]) {
  test(name, async () => {
    const eventHandlers = new Map();
    const timers = controlledMeasurementDeadline();
    const navigationError = new Error("navigation failed");
    await assert.rejects(
      navigateMeasurementPage(
        async () => {
          assert.equal(eventHandlers.has("session:Page.loadEventFired"), true);
          assert.equal(timers.active.size, 1);
          if (navigationFailure === "reject") throw navigationError;
          return { errorText: navigationError.message };
        },
        eventHandlers,
        "session",
        "http://127.0.0.1/",
        timers
      ),
      (error) =>
        navigationFailure === "reject"
          ? error === navigationError
          : error.message === navigationError.message
    );
    assert.equal(timers.active.size, 0);
    assert.equal(eventHandlers.has("session:Page.loadEventFired"), false);
  });
}

for (const { name, navigationPending } of [
  {
    name: "MeasurementLoad_TimeoutBeforeNavigationSettlesIsObservedAndCleaned",
    navigationPending: true,
  },
  {
    name: "MeasurementLoad_TimeoutAfterNavigationSettlesIsBoundedAndCleaned",
    navigationPending: false,
  },
]) {
  test(name, { timeout: 5000 }, async () => {
    const eventHandlers = new Map();
    const timers = controlledMeasurementDeadline();
    let resolveNavigation;
    const navigation = new Promise((resolveResponse) => {
      resolveNavigation = resolveResponse;
    });
    const loading = navigateMeasurementPage(
      () => navigation,
      eventHandlers,
      "session",
      "http://127.0.0.1/",
      timers
    );
    const rejection = assert.rejects(loading, { message: "Page load timeout" });
    if (!navigationPending) {
      resolveNavigation({});
      await new Promise((resolveTurn) => setImmediate(resolveTurn));
    }
    const [timer] = timers.active;
    timer.callback();
    // Give Node a full turn to detect an unobserved rejection before navigation resolves.
    await new Promise((resolveTurn) => setImmediate(resolveTurn));
    assert.equal(timers.active.size, 0);
    assert.equal(eventHandlers.has("session:Page.loadEventFired"), false);
    if (navigationPending) resolveNavigation({});
    await rejection;
  });
}

test("MeasurementLoad_LoadEventBeforeNavigationResponseSucceedsAndCleansWait", async () => {
  const eventHandlers = new Map();
  const timers = controlledMeasurementDeadline();
  await navigateMeasurementPage(
    async (method, params, sessionId) => {
      assert.equal(method, "Page.navigate");
      assert.deepEqual(params, { url: "http://127.0.0.1/" });
      assert.equal(sessionId, "session");
      eventHandlers.get("session:Page.loadEventFired")();
      return {};
    },
    eventHandlers,
    "session",
    "http://127.0.0.1/",
    timers
  );
  assert.equal(timers.active.size, 0);
  assert.equal(eventHandlers.has("session:Page.loadEventFired"), false);
});

test("MeasurementLifecycle_DelayedChildExitPrecedesServerAndProfileCleanup", async () => {
  const actions = [];
  const child = childProcessStub();
  child.kill = () => {
    child.killCalls++;
    actions.push("browser.kill");
    setImmediate(() => {
      actions.push("browser.exit");
      child.exitCode = 0;
      child.emit("exit", 0, null);
    });
    return true;
  };
  const resources = {};

  const result = await runMeasurementLifecycle(
    async (created) => {
      created.browser = child;
      created.server = serverStub(actions);
      created.profile = "profile-for-exited-child";
      return "measurement complete";
    },
    resources,
    {
      exitTimeoutMs: 41,
      ...deferredDeadline(41),
      removeProfile: async (profile, options) => {
        assert.equal(profile, "profile-for-exited-child");
        assert.deepEqual(options, { recursive: true, force: true });
        actions.push("profile.remove");
      },
    }
  );

  assert.equal(result, "measurement complete");
  assert.equal(child.killCalls, 1);
  assert.deepEqual(actions, ["browser.kill", "browser.exit", "server.close", "profile.remove"]);
});

test("MeasurementLifecycle_FalseKillFollowedByExitSucceeds", async () => {
  const actions = [];
  const child = childProcessStub();
  child.kill = () => {
    child.killCalls++;
    actions.push("browser.kill");
    queueMicrotask(() => {
      actions.push("browser.exit");
      child.signalCode = "SIGTERM";
      child.emit("exit", null, "SIGTERM");
    });
    return false;
  };

  const result = await runMeasurementLifecycle(
    async () => "measurement complete",
    { browser: child, server: serverStub(actions), profile: "exited-profile" },
    {
      exitTimeoutMs: 43,
      ...deferredDeadline(43),
      removeProfile: async (profile, options) => {
        assert.equal(profile, "exited-profile");
        assert.deepEqual(options, { recursive: true, force: true });
        actions.push("profile.remove");
      },
    }
  );

  assert.equal(result, "measurement complete");
  assert.equal(child.killCalls, 1);
  assert.equal(child.listenerCount("exit"), 0);
  assert.deepEqual(actions, ["browser.kill", "browser.exit", "server.close", "profile.remove"]);
});

test("MeasurementLifecycle_FalseKillExitStatusAtDeadlineSucceeds", async () => {
  const actions = [];
  const child = childProcessStub();
  child.kill = () => {
    child.killCalls++;
    queueMicrotask(() => {
      child.exitCode = 0;
      actions.push("browser.exited");
    });
    return false;
  };

  const errors = await cleanupMeasurementResources(
    { browser: child, server: serverStub(actions), profile: "exited-profile" },
    {
      exitTimeoutMs: 47,
      ...immediateDeadline(47),
      removeProfile: async (profile) => {
        assert.equal(profile, "exited-profile");
        actions.push("profile.remove");
      },
    }
  );

  assert.deepEqual(errors, []);
  assert.equal(child.killCalls, 1);
  assert.equal(child.listenerCount("exit"), 0);
  assert.deepEqual(actions, ["browser.exited", "server.close", "profile.remove"]);
});

test("MeasurementLifecycle_FailedKillAndUnconfirmedExitRetainProfile", async () => {
  const actions = [];
  const child = childProcessStub();
  child.kill = () => {
    child.killCalls++;
    actions.push("browser.kill");
    return false;
  };

  const errors = await cleanupMeasurementResources(
    {
      browser: child,
      server: serverStub(actions),
      profile: "profile-still-in-use",
    },
    {
      exitTimeoutMs: 53,
      ...immediateDeadline(53),
      removeProfile: async () => actions.push("profile.remove"),
    }
  );

  assert.equal(child.killCalls, 1);
  assert.deepEqual(actions, ["browser.kill", "server.close"]);
  assert.equal(child.exitCode, null);
  assert.equal(child.signalCode, null);
  assert.equal(child.listenerCount("exit"), 0);
  assert.equal(errors.length, 3);
  assert.match(errors[0].message, /kill\(\) returned false/);
  assert.match(errors[1].message, /exit was not confirmed within 53 ms/);
  assert.match(errors[2].message, /profile retained.*profile-still-in-use/i);
});

test("MeasurementLifecycle_KillExceptionAndConfirmedExitPreserveErrors", async () => {
  const actions = [];
  const child = childProcessStub();
  const killError = new Error("kill failed");
  const operationalError = new Error("measurement failed");
  child.kill = () => {
    child.killCalls++;
    actions.push("browser.kill");
    queueMicrotask(() => {
      actions.push("browser.exit");
      child.exitCode = 0;
      child.emit("exit", 0, null);
    });
    throw killError;
  };

  await assert.rejects(
    runMeasurementLifecycle(
      async () => {
        throw operationalError;
      },
      { browser: child, server: serverStub(actions), profile: "exited-profile" },
      {
        exitTimeoutMs: 59,
        ...deferredDeadline(59),
        removeProfile: async (profile) => {
          assert.equal(profile, "exited-profile");
          actions.push("profile.remove");
        },
      }
    ),
    (error) => {
      assert.ok(error instanceof AggregateError);
      assert.equal(error.cause, operationalError);
      assert.equal(error.errors.length, 2);
      assert.equal(error.errors[0], operationalError);
      assert.match(error.errors[1].message, /kill\(\) failed/);
      assert.equal(error.errors[1].cause, killError);
      return true;
    }
  );

  assert.equal(child.killCalls, 1);
  assert.equal(child.listenerCount("exit"), 0);
  assert.deepEqual(actions, ["browser.kill", "browser.exit", "server.close", "profile.remove"]);
});

test("MeasurementLifecycle_KillExceptionAndUnconfirmedExitRetainProfile", async () => {
  const actions = [];
  const child = childProcessStub();
  const killError = new Error("kill failed");
  child.kill = () => {
    child.killCalls++;
    actions.push("browser.kill");
    throw killError;
  };

  const errors = await cleanupMeasurementResources(
    { browser: child, server: serverStub(actions), profile: "profile-still-in-use" },
    {
      exitTimeoutMs: 61,
      ...immediateDeadline(61),
      removeProfile: async () => actions.push("profile.remove"),
    }
  );

  assert.equal(child.killCalls, 1);
  assert.equal(child.listenerCount("exit"), 0);
  assert.deepEqual(actions, ["browser.kill", "server.close"]);
  assert.equal(errors.length, 3);
  assert.match(errors[0].message, /kill\(\) failed/);
  assert.equal(errors[0].cause, killError);
  assert.match(errors[1].message, /exit was not confirmed within 61 ms/);
  assert.match(errors[2].message, /profile retained.*profile-still-in-use/i);
});

test("MeasurementLifecycle_UnconfirmedExitAfterSuccessfulKillIsBounded", async () => {
  const actions = [];
  const child = childProcessStub();

  const errors = await cleanupMeasurementResources(
    {
      browser: child,
      server: serverStub(actions),
      profile: "profile-still-in-use",
    },
    {
      exitTimeoutMs: 67,
      ...immediateDeadline(67),
      removeProfile: async () => actions.push("profile.remove"),
    }
  );

  assert.equal(child.killCalls, 1);
  assert.deepEqual(actions, ["server.close"]);
  assert.equal(child.exitCode, null);
  assert.equal(child.signalCode, null);
  assert.match(
    errors.map((error) => error.message).join("\n"),
    /exit was not confirmed within 67 ms[\s\S]*profile retained/
  );
});

test("MeasurementLifecycle_ServerCloseDeadlineDestroysOwnedConnectionsAndContinues", async () => {
  const actions = [];
  const child = childProcessStub();
  child.exitCode = 0;
  const server = {
    listening: true,
    close() {
      actions.push("server.close");
    },
    closeAllConnections() {
      actions.push("server.closeAllConnections");
    },
  };

  const errors = await cleanupMeasurementResources(
    { browser: child, server, profile: "profile-for-exited-child" },
    {
      exitTimeoutMs: 71,
      ...immediateDeadline(71),
      removeProfile: async () => actions.push("profile.remove"),
    }
  );

  assert.deepEqual(actions, ["server.close", "server.closeAllConnections", "profile.remove"]);
  assert.match(
    errors.map((error) => error.message).join("\n"),
    /server close was not confirmed within 71 ms/
  );
});

test("MeasurementLifecycle_SynchronousServerCloseFailureIsReported", async () => {
  const closeError = new Error("close failed");
  await assert.rejects(
    runMeasurementLifecycle(async () => "completed", {
      server: {
        listening: true,
        close() {
          throw closeError;
        },
      },
    }),
    (error) => {
      assert.ok(error instanceof AggregateError);
      assert.equal(error.errors.length, 1);
      assert.match(error.errors[0].message, /server close failed/i);
      assert.equal(error.cause, error.errors[0]);
      assert.equal(error.errors[0].cause, closeError);
      return true;
    }
  );
});

test("MeasurementLifecycle_DestroyConnectionsFailureIsPreserved", async () => {
  const destroyError = new Error("destroy failed");
  const errors = await cleanupMeasurementResources(
    {
      server: {
        listening: true,
        close() {},
        closeAllConnections() {
          throw destroyError;
        },
      },
    },
    { exitTimeoutMs: 73, ...immediateDeadline(73) }
  );
  assert.equal(errors.length, 1);
  assert.match(errors[0].message, /server close was not confirmed within 73 ms/i);
  assert.equal(errors[0].cause, destroyError);
});

test("MeasurementLifecycle_PreservesOperationalErrorAndAttemptsRemainingCleanup", async () => {
  const actions = [];
  const operationalError = new Error("CDP operation failed");
  const closeError = new Error("server close failed");
  const resources = {};

  await assert.rejects(
    runMeasurementLifecycle(
      async (created) => {
        const child = childProcessStub();
        child.exitCode = 0;
        created.browser = child;
        created.server = serverStub(actions, { closeError });
        created.profile = "profile-for-exited-child";
        throw operationalError;
      },
      resources,
      {
        removeProfile: async () => actions.push("profile.remove"),
      }
    ),
    (error) => {
      assert.ok(error instanceof AggregateError);
      assert.equal(error.cause, operationalError);
      assert.equal(error.errors[0], operationalError);
      assert.match(error.errors[1].message, /server close failed/);
      return true;
    }
  );

  assert.deepEqual(actions, ["server.close", "profile.remove"]);
});

test("MeasurementObserversAndMetrics_ExecuteAllBranchesAndClsBoundariesOffline", async () => {
  const observers = [];
  class FakePerformanceObserver {
    constructor(callback) {
      this.callback = callback;
      observers.push(this);
    }
    observe(options) {
      this.options = options;
    }
  }
  const fakeWin = {};
  installPerformanceObservers(fakeWin, FakePerformanceObserver);
  assert.equal(observers.length, 2);
  observers[0].callback({ getEntries: () => [{ startTime: 18 }, { startTime: 42 }] });
  observers[1].callback({
    getEntries: () => [
      { hadRecentInput: true, startTime: 50, value: 0.9, sources: [] },
      {
        hadRecentInput: false,
        startTime: 100,
        value: 0.04,
        sources: [{ node: { outerHTML: "x".repeat(220) } }, { node: null }],
      },
      { hadRecentInput: false, startTime: 600, value: 0.03, sources: [] },
      { hadRecentInput: false, startTime: 2000, value: 0.02, sources: [] },
    ],
  });

  const presentMetrics = extractPerformanceMetrics(fakeWin, {
    getEntriesByType: (type) =>
      type === "navigation"
        ? [{ responseStart: 11, transferSize: 512 }]
        : [{ name: "http://127.0.0.1/app.js", transferSize: 64 }],
    getEntriesByName: () => [{ startTime: 25 }],
  });
  assert.equal(presentMetrics.lcp, 42);
  assert.equal(presentMetrics.fcp, 25);
  assert.equal(presentMetrics.ttfb, 11);
  assert.equal(presentMetrics.documentTransfer, 512);
  assert.equal(Number(presentMetrics.cls.toFixed(2)), 0.07);
  assert.equal(presentMetrics.shifts[0].sources[0].length, 200);
  assert.equal(presentMetrics.shifts[0].sources[1], null);

  fakeWin.__measurement = {
    lcp: null,
    shifts: Array.from({ length: 11 }, (_, idx) => ({ time: 100 + idx * 500, value: 0.01 })),
  };
  const missingEntriesMetrics = extractPerformanceMetrics(fakeWin, {
    getEntriesByType: () => [],
    getEntriesByName: () => [],
  });
  assert.equal(missingEntriesMetrics.fcp, null);
  assert.equal(missingEntriesMetrics.ttfb, null);
  assert.equal(missingEntriesMetrics.documentTransfer, null);
  assert.equal(Number(missingEntriesMetrics.cls.toFixed(2)), 0.1);

  const server = createServer();
  const root = await mkdtemp(join(tmpdir(), "jamula-perf-escape-"));
  try {
    const cliPath = fileURLToPath(
      new URL("../scripts/measure-local-performance.mjs", import.meta.url)
    );
    const badCli = spawnSync(process.execPath, [cliPath], {
      cwd: root,
      env: { ...process.env, EDGE_PATH: join(root, "nonexistent-edge.exe") },
      encoding: "utf8",
    });
    assert.equal(badCli.status, 1);
  } finally {
    server.close();
    await rm(root, { recursive: true, force: true });
  }
});

const VALID_ORG_LD_JSON = JSON.stringify({
  "@context": "https://schema.org",
  "@type": "Organization",
  "@id": "https://jamula.net/#organization",
  name: "Jamula",
  url: "https://jamula.net/",
  logo: "https://jamula.net/apple-touch-icon.png",
});

function renderSeoHtmlFixture({
  title = "Fixture — Jamula",
  description = "Fixture description.",
  canonical = "https://jamula.net/",
  jsonLd = null,
  stylesheets = ["/assets/site.css"],
  scripts = ["/analytics-consent.js"],
  extraHead = "",
  bodyContent = "<main>fixture</main>",
} = {}) {
  const titleTag = title === null ? "" : `<title>${title}</title>`;
  const descTag = description === null ? "" : `<meta name="description" content="${description}">`;
  const canonTag = canonical === null ? "" : `<link rel="canonical" href="${canonical}">`;
  const ldTag = jsonLd === null ? "" : `<script type="application/ld+json">${jsonLd}</script>`;
  const cssTags = stylesheets.map((href) => `<link rel="stylesheet" href="${href}">`).join("");
  const jsTags = scripts.map((src) => `<script type="module" src="${src}"></script>`).join("");
  return `<!DOCTYPE html><html lang="en"><head>${titleTag}${descTag}${canonTag}${ldTag}${cssTags}${jsTags}${extraHead}</head><body>${bodyContent}</body></html>`;
}

async function createMinimalValidDistFixture(root) {
  await mkdir(join(root, "assets"), { recursive: true });
  await mkdir(join(root, "privacy"), { recursive: true });
  await mkdir(join(root, "tech", "evidence-gated-static-delivery"), { recursive: true });
  await writeFile(
    join(root, "robots.txt"),
    "User-agent: *\nAllow: /\n# comment\nSitemap: https://jamula.net/sitemap-index.xml\n"
  );
  await writeFile(
    join(root, "sitemap-index.xml"),
    '<?xml version="1.0" encoding="UTF-8"?><sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"><sitemap><loc>https://jamula.net/sitemap-0.xml</loc></sitemap></sitemapindex>'
  );
  await writeFile(
    join(root, "sitemap-0.xml"),
    '<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">' +
      EXPECTED_CANONICAL_SITEMAP_URLS.map((url) => `<url><loc>${url}</loc></url>`).join("") +
      "</urlset>"
  );
  await writeFile(join(root, "assets", "site.css"), "body{margin:0}");
  await writeFile(join(root, "analytics-consent.js"), "export {};");
  await writeFile(
    join(root, "index.html"),
    renderSeoHtmlFixture({
      canonical: "https://jamula.net/",
      jsonLd: VALID_ORG_LD_JSON,
      stylesheets: ["assets/site.css"],
    })
  );
  await writeFile(
    join(root, "privacy", "index.html"),
    renderSeoHtmlFixture({ canonical: "https://jamula.net/privacy/" })
  );
  await writeFile(
    join(root, "tech", "index.html"),
    renderSeoHtmlFixture({ canonical: "https://jamula.net/tech/" })
  );
  await writeFile(
    join(root, "tech", "evidence-gated-static-delivery", "index.html"),
    renderSeoHtmlFixture({ canonical: "https://jamula.net/tech/evidence-gated-static-delivery/" })
  );
  await writeFile(
    join(root, "404.html"),
    renderSeoHtmlFixture({ canonical: "https://jamula.net/404/" })
  );
}

test("SeoDistAudit_VerifiesRealBuiltSiteAndCleanSyntheticFixture", async () => {
  const realDist = fileURLToPath(new URL("../dist", import.meta.url));
  const realAudit = await auditBuiltSeoBaseline(realDist);
  assert.equal(realAudit.ok, true, JSON.stringify(realAudit.errors));
  assert.equal(realAudit.status, "verified");
  assert.equal(realAudit.robotsTxt.sitemapUrl, CANONICAL_SITEMAP_INDEX_URL);
  assert.equal(realAudit.robotsTxt.allowsAll, true);
  assert.ok(realAudit.robotsTxt.bytes > 0);
  assert.deepEqual(realAudit.sitemap.urls, [...EXPECTED_CANONICAL_SITEMAP_URLS]);
  assert.equal(realAudit.sitemap.excludes404, true);
  assert.deepEqual(realAudit.organizationSchema, {
    present: true,
    valid: true,
    id: "https://jamula.net/#organization",
    url: "https://jamula.net/",
  });
  assert.equal(realAudit.routes.length, 5);
  const notFoundRoute = realAudit.routes.find((entry) => entry.route === "/404.html");
  assert.equal(notFoundRoute.inSitemap, false);
  assert.equal(notFoundRoute.canonicalUrl, "https://jamula.net/404/");
  const homeRoute = realAudit.routes.find((entry) => entry.route === "/");
  assert.equal(homeRoute.hasOrganizationSchema, true);
  assert.equal(homeRoute.inSitemap, true);
  assert.ok(homeRoute.htmlBytes > 0 && homeRoute.htmlBytes <= HTML_ROUTE_BUDGET_BYTES);
  assert.ok(homeRoute.totalInitialBytes <= INITIAL_TRANSFER_BUDGET_BYTES);

  const fixtureRoot = await mkdtemp(join(tmpdir(), "jamula-seo-valid-"));
  try {
    await createMinimalValidDistFixture(fixtureRoot);
    const syntheticAudit = await auditBuiltSeoBaseline(fixtureRoot);
    assert.equal(syntheticAudit.ok, true, JSON.stringify(syntheticAudit.errors));
    assert.equal(syntheticAudit.status, "verified");
  } finally {
    await rm(fixtureRoot, { recursive: true, force: true });
  }
});

test("SeoDistAudit_FlagsDirectoryRobotsSitemapAndHtmlDefects", async () => {
  assert.equal((await auditBuiltSeoBaseline("")).ok, false);
  assert.equal((await auditBuiltSeoBaseline(null)).ok, false);

  const missingDirReport = await auditBuiltSeoBaseline(
    join(tmpdir(), "jamula-nonexistent-seo-dist-dir")
  );
  assert.equal(missingDirReport.ok, false);
  assert.match(missingDirReport.errors[0], /does not exist/);

  const root = await mkdtemp(join(tmpdir(), "jamula-seo-defects-"));
  try {
    const fileInsteadOfDir = join(root, "plain-file.txt");
    await writeFile(fileInsteadOfDir, "not a directory");
    const fileDirAudit = await auditBuiltSeoBaseline(fileInsteadOfDir);
    assert.equal(fileDirAudit.ok, false);

    const emptyDist = join(root, "empty");
    await mkdir(emptyDist);
    const emptyAudit = await auditBuiltSeoBaseline(emptyDist);
    assert.equal(emptyAudit.ok, false);
    assert.ok(emptyAudit.errors.some((msg) => msg.includes("robots.txt is missing")));
    assert.ok(emptyAudit.errors.some((msg) => msg.includes("sitemap-index.xml is missing")));
    assert.ok(emptyAudit.errors.some((msg) => msg.includes("no HTML files")));

    const crawlerBlockedDist = join(root, "crawler-blocked");
    await createMinimalValidDistFixture(crawlerBlockedDist);
    await writeFile(
      join(crawlerBlockedDist, "robots.txt"),
      "User-agent: *\nAllow: /\nUser-agent: Googlebot\nDisallow: /\nSitemap: https://jamula.net/sitemap-index.xml\n"
    );
    await writeFile(
      join(crawlerBlockedDist, "sitemap-0.xml"),
      '<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">' +
        "<!-- <url><loc>https://jamula.net/</loc></url>" +
        "<url><loc>https://jamula.net/privacy/</loc></url>" +
        "<url><loc>https://jamula.net/tech/</loc></url>" +
        "<url><loc>https://jamula.net/tech/evidence-gated-static-delivery/</loc></url> -->" +
        "</urlset>"
    );
    await writeFile(
      join(crawlerBlockedDist, "assets", "hero.png"),
      "p".repeat(IMAGE_ROUTE_BUDGET_BYTES + 1)
    );
    await writeFile(
      join(crawlerBlockedDist, "assets", "font.woff2"),
      "f".repeat(FONT_ROUTE_BUDGET_BYTES + 1)
    );
    await writeFile(join(crawlerBlockedDist, "assets", "extra.bin"), "binary");
    await writeFile(join(crawlerBlockedDist, "dep.mjs"), "export const v = 1;");
    await writeFile(
      join(crawlerBlockedDist, "assets", "site.css"),
      `/* ${"c".repeat(CSS_ROUTE_BUDGET_BYTES)} */\nbody { background: url("./font.woff2"), url("data:image/gif;base64,R0lGODlhAQABAAAAACw="); }`
    );
    await writeFile(
      join(crawlerBlockedDist, "analytics-consent.js"),
      `import "./dep.mjs";\n// ${"j".repeat(JS_ROUTE_BUDGET_BYTES)}`
    );
    await writeFile(
      join(crawlerBlockedDist, "index.html"),
      renderSeoHtmlFixture({
        canonical: "https://jamula.net/",
        jsonLd: VALID_ORG_LD_JSON,
        stylesheets: ["assets/site.css"],
        extraHead:
          '<meta name="robots" content="noindex, follow">' +
          '<style>.inline { background: url("/assets/extra.bin"); }</style>' +
          '<link rel="modulepreload" href="/dep.mjs">' +
          '<link rel="preload" href="/assets/font.woff2" as="font">' +
          '<link rel="preload" href="/assets/hero.png" as="image">' +
          '<link rel="preload" href="/assets/site.css" as="style">' +
          '<link rel="preload" href="/analytics-consent.js" as="script">' +
          '<link rel="preload" href="/assets/extra.bin">',
        bodyContent:
          '<img src="/assets/hero.png" srcset="/assets/hero.png 1x"><img src="/assets/lazy.png" loading="lazy"><main>fixture</main>',
      })
    );
    const crawlerBlockedAudit = await auditBuiltSeoBaseline(crawlerBlockedDist);
    assert.equal(crawlerBlockedAudit.ok, false);
    assert.equal(crawlerBlockedAudit.robotsTxt.allowsAll, false);
    assert.deepEqual(crawlerBlockedAudit.sitemap.urls, []);
    assert.ok(crawlerBlockedAudit.errors.some((msg) => msg.includes("no crawler-blocking groups")));
    assert.ok(
      crawlerBlockedAudit.errors.some((msg) => msg.includes("noindex/none robots directives"))
    );
    assert.ok(crawlerBlockedAudit.errors.some((msg) => msg.includes("CSS size")));
    assert.ok(crawlerBlockedAudit.errors.some((msg) => msg.includes("JavaScript size")));
    assert.ok(crawlerBlockedAudit.errors.some((msg) => msg.includes("initial fonts")));
    assert.ok(crawlerBlockedAudit.errors.some((msg) => msg.includes("initial imagery size")));

    const compactImportsDist = join(root, "compact-imports");
    await createMinimalValidDistFixture(compactImportsDist);
    const halfJsChunk = Math.floor(JS_ROUTE_BUDGET_BYTES / 2) + 64;
    await writeFile(
      join(compactImportsDist, "compact-a.mjs"),
      `export const a="${"a".repeat(halfJsChunk)}";`
    );
    await writeFile(
      join(compactImportsDist, "compact-b.mjs"),
      `export const b="${"b".repeat(halfJsChunk)}";`
    );
    await writeFile(join(compactImportsDist, "compact-c.mjs"), "export const c=1;");
    await writeFile(
      join(compactImportsDist, "analytics-consent.js"),
      'import"./compact-c.mjs";import("./compact-c.mjs");import{a}from"./compact-a.mjs";export*from"./compact-b.mjs";void a;'
    );
    const compactImportsAudit = await auditBuiltSeoBaseline(compactImportsDist);
    assert.equal(compactImportsAudit.ok, false);
    assert.ok(compactImportsAudit.errors.every((msg) => msg.includes("JavaScript size")));

    const malformedXmlDist = join(root, "malformed-xml");
    await createMinimalValidDistFixture(malformedXmlDist);
    await writeFile(
      join(malformedXmlDist, "robots.txt"),
      "User-agent: Googlebot\nSitemap: a\nSitemap: b\n"
    );
    await writeFile(join(malformedXmlDist, "sitemap-index.xml"), "<invalid/>");
    await rm(join(malformedXmlDist, "404.html"));
    const malformedXmlAudit = await auditBuiltSeoBaseline(malformedXmlDist);
    assert.equal(malformedXmlAudit.ok, false);
    assert.ok(malformedXmlAudit.errors.some((msg) => msg.includes("User-agent: *")));
    assert.ok(malformedXmlAudit.errors.some((msg) => msg.includes("Sitemap:")));
    assert.ok(malformedXmlAudit.errors.some((msg) => msg.includes("sitemapindex root")));
    assert.ok(malformedXmlAudit.errors.some((msg) => msg.includes("404.html is missing")));

    const childSitemapErrorsDist = join(root, "child-sitemap-errors");
    await createMinimalValidDistFixture(childSitemapErrorsDist);
    await writeFile(join(childSitemapErrorsDist, "bad-urlset.xml"), "<not-urlset/>");
    await writeFile(
      join(childSitemapErrorsDist, "sitemap-0.xml"),
      '<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">' +
        "<url><loc>https://jamula.net/</loc></url>" +
        "<url><loc>https://jamula.net/</loc></url>" +
        "<url><loc>http://[::1</loc></url>" +
        "<url><loc>https://jamula.com/privacy/</loc></url>" +
        "<url><loc>https://jamula.net/404.html</loc></url>" +
        "<url><loc>https://jamula.net/orphan/</loc></url>" +
        "</urlset>"
    );
    await writeFile(
      join(childSitemapErrorsDist, "sitemap-index.xml"),
      '<?xml version="1.0" encoding="UTF-8"?><sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">' +
        "<sitemap><loc>http://[::1</loc></sitemap>" +
        "<sitemap><loc>https://jamula.net/%ZZ.xml</loc></sitemap>" +
        "<sitemap><loc>https://jamula.net/%2e%2e/outside.xml</loc></sitemap>" +
        "<sitemap><loc>https://jamula.com/sitemap-other.xml</loc></sitemap>" +
        "<sitemap><loc>https://jamula.net/missing-child.xml</loc></sitemap>" +
        "<sitemap><loc>https://jamula.net/bad-urlset.xml</loc></sitemap>" +
        "<sitemap><loc>https://jamula.net/sitemap-0.xml</loc></sitemap>" +
        "</sitemapindex>"
    );
    await writeFile(
      join(childSitemapErrorsDist, "index.html"),
      renderSeoHtmlFixture({
        title: "",
        description: "",
        canonical: null,
        jsonLd: null,
        stylesheets: [
          "http://[::1",
          "/%ZZ.css",
          "https://evil.example/a.css",
          "../outside.css",
          "/missing.css",
        ],
        scripts: ["https://jamula.net/analytics-consent.js"],
        extraHead: '<meta name="other" content="1"><link><script>1</script>',
      })
    );
    const childErrorsAudit = await auditBuiltSeoBaseline(childSitemapErrorsDist);
    assert.equal(childErrorsAudit.ok, false);
    for (const expectedFragment of [
      "invalid sitemap URL",
      "non-canonical sitemap URL",
      "missing sitemap file",
      "valid urlset root",
      "duplicate <loc>",
      "invalid <loc>",
      "non-canonical <loc>",
      "exclude 404",
      "missing required canonical URL",
      "one non-empty <title>",
      'one non-empty <meta name="description">',
      "expected canonical 'https://jamula.net/'",
      "exactly one application/ld+json",
      "invalid asset URL",
      "unexpected external asset",
      "asset escapes dist root",
      "missing local asset",
      "no matching indexable HTML route",
    ]) {
      assert.ok(
        childErrorsAudit.errors.some((msg) => msg.includes(expectedFragment)),
        `Expected error containing '${expectedFragment}', got: ${JSON.stringify(childErrorsAudit.errors)}`
      );
    }

    for (const [label, jsonLd, expectedMessage] of [
      ["invalid-json", "{broken", "not valid JSON"],
      ["array-json", "[]", "must be a JSON object"],
      [
        "bad-props",
        JSON.stringify({
          "@context": "https://schema.org",
          "@type": "Corporation",
          "@id": 123,
          name: "Jamula",
          url: 456,
          logo: "https://jamula.net/apple-touch-icon.png",
          extra: true,
        }),
        "unexpected properties: extra",
      ],
    ]) {
      const orgDist = join(root, `org-${label}`);
      await createMinimalValidDistFixture(orgDist);
      await writeFile(
        join(orgDist, "sitemap-index.xml"),
        '<sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"></sitemapindex>'
      );
      await writeFile(
        join(orgDist, "index.html"),
        renderSeoHtmlFixture({
          canonical: "https://jamula.net/",
          jsonLd,
          extraHead: `<!-- ${"x".repeat(HTML_ROUTE_BUDGET_BYTES)} -->`,
        })
      );
      await writeFile(
        join(orgDist, "assets", "site.css"),
        `/* ${"y".repeat(INITIAL_TRANSFER_BUDGET_BYTES)} */`
      );
      await writeFile(
        join(orgDist, "extra.html"),
        renderSeoHtmlFixture({ canonical: "https://jamula.net/extra.html" })
      );
      const orgAudit = await auditBuiltSeoBaseline(orgDist);
      assert.equal(orgAudit.ok, false);
      assert.ok(orgAudit.errors.some((msg) => msg.includes(expectedMessage)));
      assert.ok(orgAudit.errors.some((msg) => msg.includes("must reference")));
      assert.ok(orgAudit.errors.some((msg) => msg.includes("HTML size")));
      assert.ok(orgAudit.errors.some((msg) => msg.includes("initial static asset size")));
      assert.ok(orgAudit.errors.some((msg) => msg.includes("extra.html: indexable canonical URL")));
    }
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

function createHealthyIndexingPages({ allIndexed = false } = {}) {
  return EXPECTED_CANONICAL_SITEMAP_URLS.map((url, idx) => ({
    url,
    indexed: allIndexed || idx === 0,
    status:
      allIndexed || idx === 0 ? "Submitted and indexed" : "Discovered - currently not indexed",
    googleSelectedCanonical: allIndexed || idx === 0 ? url : "N/A",
  }));
}

function createSearchConsoleSnapshot(overrides = {}) {
  return {
    property: CANONICAL_GSC_PROPERTY,
    capturedOn: "2026-12-12",
    searchType: "Web",
    startDate: "2026-12-07",
    endDate: "2026-12-10",
    sitemapUrl: CANONICAL_SITEMAP_INDEX_URL,
    sitemapStatus: "Success",
    sitemapDiscoveredPages: EXPECTED_CANONICAL_SITEMAP_URLS.length,
    performance: { clicks: 0, impressions: 0, ctr: 0, position: null },
    performanceCoverage: {
      queryRowCount: 0,
      pageRowCount: 0,
    },
    pages: createHealthyIndexingPages(),
    ...overrides,
  };
}

test("SearchConsoleValidator_ClassifiesZeroAndLowImpressionsAsInsufficientEvidence", async () => {
  const zeroReport = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      performance: { clicks: 0, impressions: 0, ctr: "--", position: "--" },
      pages: [
        ...createHealthyIndexingPages({ allIndexed: false }),
        {
          url: "https://www.jamula.net/",
          indexed: false,
          status: "Alternate page with proper canonical tag",
          googleSelectedCanonical: "https://jamula.net/",
        },
        {
          url: "http://jamula.net/privacy/",
          indexed: false,
          status: "Page with redirect",
          googleSelectedCanonical: "N/A",
        },
        {
          url: "https://jamula.com/tech/",
          indexed: false,
          status: "Discovered - currently not indexed",
          googleSelectedCanonical: "N/A",
        },
      ],
    })
  );
  assert.equal(zeroReport.ok, true, JSON.stringify(zeroReport.errors));
  assert.equal(zeroReport.status, "insufficient-evidence");
  assert.equal(zeroReport.rankingClaimPermitted, false);
  assert.equal(zeroReport.performance.clicks, 0);
  assert.equal(zeroReport.performance.impressions, 0);
  assert.equal(zeroReport.performance.averagePosition, null);
  assert.equal(zeroReport.indexing.indexedCanonicalCount, 1);
  assert.equal(zeroReport.indexing.unindexedCanonicalCount, 3);
  assert.equal(zeroReport.sitemap.discoveredPages, EXPECTED_CANONICAL_SITEMAP_URLS.length);
  assert.deepEqual(zeroReport.homepageInspection, {
    provided: false,
    url: null,
    inspectedOn: null,
    indexed: null,
    status: null,
    googleSelectedCanonical: null,
  });
  assert.ok(
    zeroReport.limitations.some((item) =>
      item.includes("Homepage URL Inspection evidence is missing")
    )
  );
  assert.deepEqual(zeroReport.performanceCoverage, {
    queries: { rowCount: 0, source: "metadata" },
    pages: { rowCount: 0, source: "metadata" },
  });
  assert.ok(
    zeroReport.limitations.some((item) => item.includes(`${MIN_EVIDENCE_IMPRESSIONS}-impression`))
  );
  assert.ok(zeroReport.limitations.some((item) => item.includes("pending indexing")));

  const root = await mkdtemp(join(tmpdir(), "jamula-gsc-dir-"));
  try {
    await writeFile(
      join(root, "metadata.json"),
      JSON.stringify({
        property: CANONICAL_GSC_PROPERTY,
        capturedOn: "2026-12-12",
        searchType: "Web",
        sitemapUrl: CANONICAL_SITEMAP_INDEX_URL,
        sitemapStatus: "Success",
        sitemapDiscoveredPages: EXPECTED_CANONICAL_SITEMAP_URLS.length,
      })
    );
    await writeFile(
      join(root, "Dates.csv"),
      "\uFEFFDate,Clicks,Impressions,CTR,Position\r\n" +
        "2026-12-08,0,0,--,--\r\n" +
        '2026-12-09,1,12,"8.33%",4.5\r\n'
    );
    await writeFile(
      join(root, "Indexing.csv"),
      "URL,Status,GoogleCanonical\n" +
        "https://jamula.net/,URL is on Google,https://jamula.net/\n" +
        "https://jamula.net/privacy/,Page is not indexed: URL is unknown to Google,\n" +
        "https://jamula.net/tech/,URL is unknown to Google,\n" +
        "https://jamula.net/tech/evidence-gated-static-delivery/,Page is indexed,Inspected URL\n"
    );
    await writeFile(
      join(root, "Queries.csv"),
      "Top queries,Clicks,Impressions,CTR,Position\njamula,1,12,8.33%,4.5\n"
    );
    await writeFile(
      join(root, "Pages.csv"),
      "Top pages,Clicks,Impressions,CTR,Position\nhttps://jamula.net/,1,12,8.33%,4.5\n"
    );

    const lowCsvDirReport = await validateSearchConsoleSnapshot(root);
    assert.equal(lowCsvDirReport.ok, true, JSON.stringify(lowCsvDirReport.errors));
    assert.equal(lowCsvDirReport.status, "insufficient-evidence");
    assert.deepEqual(lowCsvDirReport.dateWindow, {
      startDate: "2026-12-08",
      endDate: "2026-12-09",
    });
    assert.equal(lowCsvDirReport.performance.clicks, 1);
    assert.equal(lowCsvDirReport.performance.impressions, 12);
    assert.equal(lowCsvDirReport.performance.averagePosition, 4.5);
    assert.equal(lowCsvDirReport.indexing.indexedCanonicalCount, 2);
    assert.equal(lowCsvDirReport.indexing.unindexedCanonicalCount, 2);
    assert.deepEqual(lowCsvDirReport.performanceCoverage, {
      queries: { rowCount: 1, source: "Queries.csv" },
      pages: { rowCount: 1, source: "Pages.csv" },
    });

    await writeFile(
      join(root, "Dates.csv"),
      "Date,Clicks,Impressions,CTR,Position\n2026-12-10,0,0,0,0\n"
    );
    await writeFile(join(root, "Queries.csv"), "Top queries,Clicks,Impressions,CTR,Position\n");
    await writeFile(join(root, "Pages.csv"), "Top pages,Clicks,Impressions,CTR,Position\n");
    const headerOnlyCoverageReport = await validateSearchConsoleSnapshot(root);
    assert.equal(
      headerOnlyCoverageReport.ok,
      true,
      JSON.stringify(headerOnlyCoverageReport.errors)
    );
    assert.equal(headerOnlyCoverageReport.status, "insufficient-evidence");
    assert.deepEqual(headerOnlyCoverageReport.performanceCoverage, {
      queries: { rowCount: 0, source: "Queries.csv" },
      pages: { rowCount: 0, source: "Pages.csv" },
    });
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("SearchConsoleValidator_RecordsBaselineAboveThresholdWithoutRankingClaims", async () => {
  const root = await mkdtemp(join(tmpdir(), "jamula-gsc-sufficient-"));
  try {
    const jsonSnapshotPath = join(root, "snapshot.json");
    await writeFile(
      jsonSnapshotPath,
      JSON.stringify(
        createSearchConsoleSnapshot({
          performance: { clicks: 6, impressions: 50, position: 3.4 },
          pages: createHealthyIndexingPages({ allIndexed: true }),
        })
      )
    );
    const jsonReport = await validateSearchConsoleSnapshot(jsonSnapshotPath);
    assert.equal(jsonReport.ok, true, JSON.stringify(jsonReport.errors));
    assert.equal(jsonReport.status, "baseline-recorded");
    assert.equal(jsonReport.rankingClaimPermitted, false);
    assert.equal(jsonReport.performance.ctrPercent, 12);
    assert.equal(jsonReport.performance.averagePosition, 3.4);
    assert.equal(jsonReport.indexing.indexedCanonicalCount, 4);
    assert.equal(jsonReport.indexing.unindexedCanonicalCount, 0);
    assert.ok(jsonReport.limitations.some((item) => item.includes("do not claim discoverability")));

    const summaryCsvPath = join(root, "Performance.csv");
    await writeFile(summaryCsvPath, 'Clicks,Impressions,CTR,Position\n"1,200","24,000",5%,2.75\n');
    const csvFileReport = await validateSearchConsoleSnapshot(summaryCsvPath, {
      metadata: {
        property: CANONICAL_GSC_PROPERTY,
        capturedOn: "2026-12-12",
        searchType: "Web",
        startDate: "2026-12-01",
        endDate: "2026-12-10",
        sitemapUrl: CANONICAL_SITEMAP_INDEX_URL,
        sitemapStatus: "Success",
        sitemapDiscoveredPages: EXPECTED_CANONICAL_SITEMAP_URLS.length,
        performanceCoverage: { queryRowCount: 1, pageRowCount: 1 },
        pages: createHealthyIndexingPages({ allIndexed: true }),
      },
    });
    assert.equal(csvFileReport.ok, true, JSON.stringify(csvFileReport.errors));
    assert.equal(csvFileReport.status, "baseline-recorded");
    assert.equal(csvFileReport.performance.clicks, 1200);
    assert.equal(csvFileReport.performance.impressions, 24000);
    assert.equal(csvFileReport.performance.ctrPercent, 5);
    assert.equal(csvFileReport.performance.averagePosition, 2.75);

    const zeroSummaryCsv = join(root, "zero.csv");
    await writeFile(zeroSummaryCsv, "Clicks,Impressions,CTR,Position\n0,0,,0\n");
    const zeroCsvReport = await validateSearchConsoleSnapshot(zeroSummaryCsv, {
      metadata: {
        property: CANONICAL_GSC_PROPERTY,
        capturedOn: "2026-12-12",
        searchType: "Web",
        startDate: "2026-12-07",
        endDate: "2026-12-07",
        sitemapUrl: CANONICAL_SITEMAP_INDEX_URL,
        sitemapStatus: "Success",
        sitemapDiscoveredPages: EXPECTED_CANONICAL_SITEMAP_URLS.length,
        performanceCoverage: { queryRowCount: 0, pageRowCount: 0 },
        pages: createHealthyIndexingPages({ allIndexed: true }),
      },
    });
    assert.equal(zeroCsvReport.ok, true);
    assert.equal(zeroCsvReport.status, "insufficient-evidence");
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("SearchConsoleValidator_ReportsAdditionalIndexedUrlsWithoutWeakeningCanonicalChecks", async () => {
  const extraPage = {
    url: "https://jamula.net/llms-full.txt",
    indexed: true,
    status: "Indexed",
  };
  const valid = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      pages: [...createHealthyIndexingPages({ allIndexed: true }), extraPage],
    })
  );
  assert.equal(valid.ok, true);
  assert.equal(valid.indexing.additionalIndexedCount, 1);
  assert.deepEqual(valid.technicalDefects, []);

  const missing = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      pages: [...createHealthyIndexingPages({ allIndexed: true }).slice(1), extraPage],
    })
  );
  assert.equal(missing.ok, false);
  assert.deepEqual(missing.indexing.missingCanonicalUrls, ["https://jamula.net/"]);

  const conflictPages = createHealthyIndexingPages({ allIndexed: true });
  conflictPages[0].googleSelectedCanonical = "https://jamula.com/";
  const conflicting = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({ pages: [...conflictPages, extraPage] })
  );
  assert.equal(conflicting.ok, false);
  assert.ok(
    conflicting.technicalDefects.some((defect) => defect.includes("googleSelectedCanonical"))
  );

  const alias = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      pages: [
        ...createHealthyIndexingPages({ allIndexed: true }),
        { url: "https://www.jamula.net/", indexed: true, status: "Indexed" },
      ],
    })
  );
  assert.equal(alias.ok, false);
  assert.match(alias.technicalDefects[0], /Non-canonical sitemap URL is indexed/);

  for (const aliasUrl of [
    "https://jamula.net/index.html",
    "https://jamula.net/privacy/index.html",
    "https://www.jamula.net/privacy",
  ]) {
    const indexedAlias = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        pages: [
          ...createHealthyIndexingPages({ allIndexed: true }),
          { url: aliasUrl, indexed: true, status: "Indexed" },
        ],
      })
    );
    assert.equal(indexedAlias.ok, false, aliasUrl);
    assert.equal(indexedAlias.indexing.additionalIndexedCount, 0, aliasUrl);
    assert.ok(
      indexedAlias.technicalDefects.some((defect) =>
        defect.includes(`Non-canonical sitemap URL is indexed: ${aliasUrl}`)
      ),
      aliasUrl
    );
  }

  const redirect = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      pages: [
        ...createHealthyIndexingPages({ allIndexed: true }),
        { url: "https://jamula.net/privacy", indexed: false, status: "Page with redirect" },
      ],
    })
  );
  assert.equal(redirect.ok, true);
  assert.deepEqual(redirect.technicalDefects, []);
});

test("SearchConsoleValidator_DistinguishesDatedHomepageInspectionFromPageReport", async () => {
  const inspection = {
    url: "https://jamula.net/",
    inspectedOn: "2026-12-11",
    indexed: true,
    status: "URL is on Google",
    googleSelectedCanonical: "Inspected URL",
  };
  const snapshot = createSearchConsoleSnapshot({
    homepageInspection: inspection,
    pages: createHealthyIndexingPages({ allIndexed: true }),
  });
  const indexed = await validateSearchConsoleSnapshot(snapshot);
  assert.equal(indexed.ok, true, JSON.stringify(indexed.errors));
  assert.deepEqual(indexed.homepageInspection, {
    ...inspection,
    provided: true,
    googleSelectedCanonical: "https://jamula.net/",
  });
  assert.equal(
    indexed.limitations.some((item) => item.includes("do not claim discoverability")),
    false
  );

  const pendingInspection = {
    ...inspection,
    indexed: false,
    status: "URL is not on Google: Discovered - currently not indexed",
    googleSelectedCanonical: null,
  };
  const pending = await validateSearchConsoleSnapshot({
    ...snapshot,
    homepageInspection: pendingInspection,
  });
  assert.equal(pending.ok, true, JSON.stringify(pending.errors));
  assert.equal(pending.homepageInspection.indexed, false);
  assert.equal(pending.homepageInspection.googleSelectedCanonical, null);
  assert.equal(pending.indexing.indexedCanonicalCount, 4);
  assert.ok(pending.limitations.some((item) => item.includes("homepage was not indexed")));

  const barePending = await validateSearchConsoleSnapshot({
    ...snapshot,
    homepageInspection: { ...pendingInspection, status: "URL is not on Google" },
  });
  assert.equal(barePending.ok, true, JSON.stringify(barePending.errors));
  assert.equal(barePending.homepageInspection.indexed, false);

  const root = await mkdtemp(join(tmpdir(), "jamula-gsc-inspection-"));
  try {
    const { pages, performance, ...metadata } = snapshot;
    await writeFile(join(root, "metadata.json"), JSON.stringify({ ...metadata, performance }));
    await writeFile(
      join(root, "Indexing.csv"),
      "URL,Status,GoogleCanonical\n" +
        pages.map((page) => `${page.url},${page.status},${page.googleSelectedCanonical}`).join("\n")
    );
    const fromDirectory = await validateSearchConsoleSnapshot(root);
    assert.equal(fromDirectory.ok, true, JSON.stringify(fromDirectory.errors));
    assert.deepEqual(fromDirectory.homepageInspection, indexed.homepageInspection);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("SearchConsoleValidator_RejectsInspectedUrlAliasForUnindexedHomepage", async () => {
  const inspection = {
    url: "https://jamula.net/",
    inspectedOn: "2026-12-12",
    indexed: false,
    status: "Discovered - currently not indexed",
  };
  for (const googleSelectedCanonical of ["Inspected URL", " inspected url "]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        homepageInspection: { ...inspection, googleSelectedCanonical },
      })
    );
    assert.equal(report.ok, false);
    assert.equal(report.homepageInspection.googleSelectedCanonical, null);
    assert.deepEqual(report.errors, [
      "Unindexed homepage URL Inspection must not use 'Inspected URL' as googleSelectedCanonical; provide an explicit Google-selected URL or omit it.",
    ]);
    assert.deepEqual(report.technicalDefects, []);
  }

  for (const [googleSelectedCanonical, expectedCanonical] of [
    [null, null],
    ["", null],
    ["https://jamula.net/", "https://jamula.net/"],
  ]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        homepageInspection: { ...inspection, googleSelectedCanonical },
      })
    );
    assert.equal(report.ok, true, JSON.stringify(report.errors));
    assert.equal(report.homepageInspection.googleSelectedCanonical, expectedCanonical);
  }
});

test("SearchConsoleValidator_RejectsInvalidHomepageInspectionAndReportsCanonicalDefect", async () => {
  const validInspection = {
    url: "https://jamula.net/",
    inspectedOn: "2026-12-12",
    indexed: true,
    status: "Page is indexed",
    googleSelectedCanonical: "https://jamula.net/",
  };
  for (const [inspection, expectedError] of [
    [null, /must be an object/],
    [{ ...validInspection, url: "https://jamula.com/" }, /must identify 'https:\/\/jamula\.net\/'/],
    [{ ...validInspection, inspectedOn: "2026-02-30" }, /Invalid homepage URL Inspection date/],
    [{ ...validInspection, inspectedOn: "2026-12-13" }, /date is after capture date/],
    [{ ...validInspection, indexed: "false" }, /indexed must be a boolean/],
    [{ ...validInspection, status: "" }, /status must be non-empty/],
    [{ ...validInspection, status: "URL is not on Google" }, /conflicts with status/],
    [{ ...validInspection, indexed: false, status: "URL is on Google" }, /conflicts with status/],
    [
      { ...validInspection, googleSelectedCanonical: true },
      /googleSelectedCanonical must be a string/,
    ],
    [{ ...validInspection, googleSelectedCanonical: "" }, /must include googleSelectedCanonical/],
  ]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({ homepageInspection: inspection })
    );
    assert.equal(report.ok, false, JSON.stringify(report));
    assert.ok(
      report.errors.some((error) => expectedError.test(error)),
      JSON.stringify(report)
    );
  }

  for (const indexed of [true, false]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        homepageInspection: {
          ...validInspection,
          indexed,
          status: indexed ? "URL is on Google" : "Discovered - currently not indexed",
          googleSelectedCanonical: "https://jamula.com/",
        },
      })
    );
    assert.equal(report.ok, false);
    assert.deepEqual(report.errors, []);
    assert.deepEqual(report.technicalDefects, [
      "Homepage URL Inspection selected a non-canonical URL: 'https://jamula.com/'.",
    ]);
  }

  for (const status of [
    "URL is not on Google: Not found (404)",
    "Page is not indexed: Server error (5xx)",
    "Page is not indexed: Blocked by robots.txt",
    "Page is not indexed: Excluded by 'noindex' tag",
    "Page is not indexed: Duplicate, Google chose different canonical than user",
    "URL is not on Google: Blocked due to access forbidden (403)",
    "Page is not indexed: Blocked due to unauthorized request (401)",
    "URL is not on Google: Blocked due to other 4xx issue (4xx)",
    "Page is not indexed: Duplicate without user-selected canonical",
  ]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        homepageInspection: {
          ...validInspection,
          indexed: false,
          status,
          googleSelectedCanonical: null,
        },
      })
    );
    assert.equal(report.ok, false);
    assert.deepEqual(report.errors, []);
    assert.deepEqual(report.technicalDefects, [
      `Homepage URL Inspection reported a crawl/indexing defect: '${status}'.`,
    ]);
  }
});

test("SearchConsoleValidator_RejectsUnknownOrContradictoryHomepageStatuses", async () => {
  const inspection = {
    url: "https://jamula.net/",
    inspectedOn: "2026-12-12",
    googleSelectedCanonical: "https://jamula.net/",
  };
  const snapshot = createSearchConsoleSnapshot({
    performance: { clicks: 2, impressions: 40, ctr: "5%", position: 3.1 },
    pages: createHealthyIndexingPages({ allIndexed: true }),
  });

  for (const status of [
    "Submitted and indexed",
    "Indexed",
    "Page is indexed",
    "URL is on Google",
  ]) {
    const report = await validateSearchConsoleSnapshot({
      ...snapshot,
      homepageInspection: { ...inspection, indexed: true, status },
    });
    assert.equal(report.ok, true, JSON.stringify(report));
    assert.equal(report.status, "baseline-recorded", status);
  }

  for (const status of [
    "garbled",
    "URL is not on Google: garbled",
    "Page is not indexed: garbled",
    "URL is on Google: garbled",
    "URL is not on Google: 404 garbled",
    "URL is not on Google:",
  ]) {
    for (const indexed of [true, false]) {
      const report = await validateSearchConsoleSnapshot({
        ...snapshot,
        homepageInspection: { ...inspection, indexed, status },
      });
      assert.equal(report.ok, false, status);
      assert.equal(report.status, "failed", status);
      assert.deepEqual(
        report.errors,
        [`Homepage URL Inspection status is unrecognized: '${status}'.`],
        status
      );
      assert.deepEqual(report.technicalDefects, [], status);
    }
  }

  for (const status of [
    "URL is not on Google: Page is indexed",
    "Page is not indexed: URL is on Google",
  ]) {
    for (const indexed of [true, false]) {
      const report = await validateSearchConsoleSnapshot({
        ...snapshot,
        homepageInspection: { ...inspection, indexed, status },
      });
      assert.equal(report.ok, false, status);
      assert.equal(report.status, "failed", status);
      assert.deepEqual(
        report.errors,
        [`Homepage URL Inspection indexed value conflicts with status '${status}'.`],
        status
      );
      assert.deepEqual(report.technicalDefects, [], status);
    }
  }

  const unindexed = await validateSearchConsoleSnapshot({
    ...snapshot,
    homepageInspection: {
      ...inspection,
      indexed: false,
      status: "Page is not indexed: URL is unknown to Google",
    },
  });
  assert.equal(unindexed.ok, true, JSON.stringify(unindexed));
  assert.equal(unindexed.status, "baseline-recorded");
  assert.ok(unindexed.limitations.some((item) => item.includes("homepage was not indexed")));
});

test("SearchConsoleValidator_ClassifiesBareHomepageNonIndexedStatuses", async () => {
  const inspection = {
    url: "https://jamula.net/",
    inspectedOn: "2026-12-12",
    googleSelectedCanonical: "https://jamula.net/",
  };
  const nonDefectiveStatuses = [
    "Discovered - currently not indexed",
    "Crawled - currently not indexed",
    "URL is unknown to Google",
    "Alternate page with proper canonical tag",
  ];
  const defectiveStatuses = [
    "Not found (404)",
    "Soft 404",
    "Server error (5xx)",
    "Blocked by robots.txt",
    "Excluded by 'noindex' tag",
    "Duplicate, Google chose different canonical than user",
    "Canonical mismatch",
    "Blocked due to access forbidden (403)",
    "Blocked due to unauthorized request (401)",
    "Blocked due to other 4xx issue (4xx)",
    "Blocked due to other 4xx issue (429)",
    "Duplicate without user-selected canonical",
  ];

  for (const status of [...nonDefectiveStatuses, ...defectiveStatuses]) {
    const contradictory = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        pages: createHealthyIndexingPages({ allIndexed: true }),
        homepageInspection: { ...inspection, indexed: true, status },
      })
    );
    assert.equal(contradictory.ok, false, status);
    assert.deepEqual(
      contradictory.errors,
      [`Homepage URL Inspection indexed value conflicts with status '${status}'.`],
      status
    );
    assert.deepEqual(contradictory.technicalDefects, [], status);

    const unindexed = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        pages: createHealthyIndexingPages({ allIndexed: true }),
        homepageInspection: {
          ...inspection,
          indexed: false,
          status,
          googleSelectedCanonical: null,
        },
      })
    );
    assert.deepEqual(unindexed.errors, [], status);
    assert.equal(unindexed.homepageInspection.indexed, false, status);
    assert.ok(
      unindexed.limitations.some((item) => item.includes("homepage was not indexed")),
      status
    );
    if (nonDefectiveStatuses.includes(status)) {
      assert.equal(unindexed.ok, true, status);
      assert.equal(unindexed.status, "insufficient-evidence", status);
      assert.deepEqual(unindexed.technicalDefects, [], status);
    } else {
      assert.equal(unindexed.ok, false, status);
      assert.deepEqual(
        unindexed.technicalDefects,
        [`Homepage URL Inspection reported a crawl/indexing defect: '${status}'.`],
        status
      );
    }
  }
});

test("SearchConsoleValidator_ReportsHomepageRedirectDefects", async () => {
  for (const status of [
    "Redirect error",
    "Page with redirect",
    "URL is not on Google: Redirect error",
    "URL is not on Google: Page with redirect",
    "Page is not indexed: Redirect error",
    "Page is not indexed: Page with redirect",
  ]) {
    const inspection = {
      url: "https://jamula.net/",
      inspectedOn: "2026-12-12",
      indexed: false,
      status,
    };
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        pages: createHealthyIndexingPages({ allIndexed: true }),
        homepageInspection: inspection,
      })
    );
    assert.equal(report.ok, false, status);
    assert.equal(report.status, "failed", status);
    assert.deepEqual(report.errors, [], status);
    assert.deepEqual(
      report.technicalDefects,
      [`Homepage URL Inspection reported a crawl/indexing defect: '${status}'.`],
      status
    );
    assert.ok(
      report.limitations.some((item) => item.includes("homepage was not indexed")),
      status
    );

    const contradictory = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        pages: createHealthyIndexingPages({ allIndexed: true }),
        homepageInspection: {
          ...inspection,
          indexed: true,
          googleSelectedCanonical: "https://jamula.net/",
        },
      })
    );
    assert.equal(contradictory.ok, false, status);
    assert.deepEqual(
      contradictory.errors,
      [`Homepage URL Inspection indexed value conflicts with status '${status}'.`],
      status
    );
  }
});

test("SearchConsoleValidator_RejectsMalformedCsvJsonPropertyDatesAndCrawlDefects", async () => {
  assert.throws(() => parseCsvRecords(""), /empty/);
  assert.throws(() => parseCsvRecords('Header\n"unterminated'), /unterminated quoted field/);
  assert.throws(() => parseCsvRecords("Clicks,Impressions"), /at least one data row/);
  assert.throws(() => parseCsvRecords("Clicks,\n1,2"), /non-empty headers/);
  assert.throws(
    () => parseCsvRecords("Clicks,cLiCkS,Impressions\n1,0,1"),
    /duplicate header 'clicks'/
  );
  assert.throws(() => parseCsvRecords("Clicks,Impressions\n1"), /expected 2/);
  assert.deepEqual(
    parseCsvRecords("Queries,Clicks,Impressions,CTR,Position", {
      allowEmptyDataRows: true,
    }),
    []
  );
  const escapedRecords = parseCsvRecords('Reason,Note\n"Duplicate, ""canonical""","ok"');
  assert.deepEqual(escapedRecords, [{ Reason: 'Duplicate, "canonical"', Note: "ok" }]);

  for (const invalidInput of [null, "", [], join(tmpdir(), "missing-gsc-snapshot.json")]) {
    const res = await validateSearchConsoleSnapshot(invalidInput);
    assert.equal(res.ok, false);
    assert.equal(res.status, "failed");
  }

  const badMetricsAndCrawl = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      property: "https://jamula.net/",
      capturedOn: "not-a-date",
      searchType: "Image",
      startDate: "2026-02-30",
      endDate: "2026-02-01",
      sitemapUrl: "https://jamula.com/sitemap.xml",
      sitemapStatus: "Couldn't fetch",
      sitemapDiscoveredPages: 3,
      performance: null,
      pages: [
        { url: "", indexed: false, status: "Discovered - currently not indexed" },
        {
          url: "https://jamula.net/",
          indexed: false,
          status: "Duplicate, Google chose different canonical than user",
          googleSelectedCanonical: "https://jamula.com/",
        },
        { url: "https://jamula.net/", indexed: true, status: "Indexed" },
        { url: "https://jamula.net/privacy/", indexed: false, status: "" },
        { url: "https://jamula.com/", indexed: true, status: "Indexed" },
        { url: "https://www.jamula.com/nonexistent", indexed: false, status: "Server error (5xx)" },
        {
          url: "https://www.jamula.net/privacy/",
          indexed: false,
          status: "Alternate page with proper canonical tag",
          googleSelectedCanonical: "https://jamula.net/",
        },
        { url: "http://[::1", indexed: false, status: "Excluded" },
      ],
    })
  );
  assert.equal(badMetricsAndCrawl.ok, false);
  assert.equal(badMetricsAndCrawl.status, "failed");
  assert.equal(badMetricsAndCrawl.indexing.missingCanonicalUrls.length, 2);
  assert.equal(badMetricsAndCrawl.technicalDefects.length, 5);
  assert.ok(
    badMetricsAndCrawl.technicalDefects.some((msg) =>
      msg.includes("Canonical mismatch on alternate host https://www.jamula.net/privacy/")
    )
  );

  for (const [aliasUrl, alternateFailureStatus, googleSelectedCanonical, expectedDefectPattern] of [
    [
      "https://www.jamula.net/privacy/",
      "Blocked by robots.txt",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "https://www.jamula.net/privacy/",
      "Excluded by ‘noindex’ tag",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "https://jamula.com/privacy/",
      "Excluded by 'noindex' tag",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/jamula\.com\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "https://www.jamula.net/privacy/",
      "Not found (404)",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "https://www.jamula.com/tech/",
      "Soft 404",
      "https://jamula.net/tech/",
      /Alternate-host route https:\/\/www\.jamula\.com\/tech\/ failed crawl\/indexing check/,
    ],
    [
      "https://www.jamula.net/privacy/",
      "Page with redirect",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "http://www.jamula.net/privacy/",
      "Blocked by robots.txt",
      "N/A",
      /Alternate-host route http:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "ftp://www.jamula.net/privacy/",
      "Alternate page with proper canonical tag",
      "https://jamula.net/privacy/",
      /Alternate-host route ftp:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check/,
    ],
    [
      "https://www.jamula.net/privacy/",
      "",
      "https://jamula.net/privacy/",
      /Alternate-host route https:\/\/www\.jamula\.net\/privacy\/ failed crawl\/indexing check: missing indexing status/,
    ],
    [
      "https://www.jamula.net/privacy/",
      "URL is not on Google: Alternate page with proper canonical tag",
      "Inspected URL",
      /Canonical mismatch on alternate host https:\/\/www\.jamula\.net\/privacy\/: expected 'https:\/\/jamula\.net\/privacy\/', received 'Inspected URL'/,
    ],
  ]) {
    const alternateFailureReport = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        performance: { clicks: 2, impressions: 40, ctr: "5%", position: 3.1 },
        pages: [
          ...createHealthyIndexingPages({ allIndexed: true }),
          {
            url: aliasUrl,
            indexed: false,
            status: alternateFailureStatus,
            googleSelectedCanonical,
          },
        ],
      })
    );
    assert.equal(alternateFailureReport.ok, false);
    assert.equal(alternateFailureReport.status, "failed");
    assert.deepEqual(alternateFailureReport.errors, []);
    assert.equal(alternateFailureReport.technicalDefects.length, 1);
    assert.match(alternateFailureReport.technicalDefects[0], expectedDefectPattern);
  }
  for (const fragment of [
    "Expected Search Console property",
    "Invalid Search Console capture date",
    "Expected Search Console searchType",
    "Invalid Search Console date window",
    "Expected sitemapUrl",
    "Expected sitemapStatus",
    "Expected sitemapDiscoveredPages",
    "performance metrics",
    "missing a URL",
    "Duplicate indexing page entry",
    "missing canonical sitemap URL",
  ]) {
    assert.ok(
      badMetricsAndCrawl.errors.some((msg) => msg.includes(fragment)),
      `Expected error '${fragment}' in ${JSON.stringify(badMetricsAndCrawl.errors)}`
    );
  }

  for (const [badPerf, expectedError] of [
    [{ clicks: -1, impressions: 5, ctr: 10, position: 2 }, /Clicks must be a finite non-negative/],
    [{ clicks: "abc", impressions: 5, ctr: 10, position: 2 }, /Clicks must be a non-negative/],
    [{ clicks: 1, impressions: 5, ctr: 150, position: 2 }, /CTR must be between 0 and 100/],
    [{ clicks: 1, impressions: 5, ctr: "bad%", position: 2 }, /CTR must be a valid percentage/],
    [{ clicks: 1, impressions: 5, ctr: "105%", position: 2 }, /CTR cannot exceed 100%/],
    [{ clicks: 1, impressions: 5, position: 0.5 }, /Position must be >= 1/],
  ]) {
    const report = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        performance: badPerf,
        pages: createHealthyIndexingPages({ allIndexed: true }),
      })
    );
    assert.equal(report.ok, false);
    assert.equal(report.errors.length, 1, JSON.stringify(report.errors));
    assert.match(report.errors[0], expectedError);
  }

  const validZeroMetricReport = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      performance: { clicks: 0, impressions: 0 },
      pages: createHealthyIndexingPages({ allIndexed: true }),
    })
  );
  assert.equal(validZeroMetricReport.ok, true, JSON.stringify(validZeroMetricReport.errors));
  assert.equal(validZeroMetricReport.status, "insufficient-evidence");

  const missingCoverage = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({ performanceCoverage: {} })
  );
  assert.equal(missingCoverage.ok, false);
  assert.ok(missingCoverage.errors.some((msg) => msg.includes("Queries.csv")));
  assert.ok(missingCoverage.errors.some((msg) => msg.includes("Pages.csv")));

  const mismatchedCoverage = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      queryPerformanceCsv: "Top queries,Clicks,Impressions,CTR,Position\njamula,0,1,0%,2\n",
      performanceCoverage: { queryRowCount: 2, pageRowCount: 0 },
    })
  );
  assert.equal(mismatchedCoverage.ok, false);
  assert.ok(mismatchedCoverage.errors.some((msg) => msg.includes("Queries row count mismatch")));

  for (const [csvField, metadataField, csvText] of [
    [
      "queryPerformanceCsv",
      "queryRowCount",
      "Top queries,Clicks,Impressions,CTR,Position\n,0,1,0%,2\n",
    ],
    [
      "pagePerformanceCsv",
      "pageRowCount",
      "Top pages,Clicks,Impressions,CTR,Position\n,0,1,0%,2\n",
    ],
  ]) {
    const emptyDimensionReport = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        [csvField]: csvText,
        performanceCoverage: { queryRowCount: 0, pageRowCount: 0, [metadataField]: 1 },
      })
    );
    assert.equal(emptyDimensionReport.ok, false);
    assert.ok(emptyDimensionReport.errors.some((msg) => msg.includes("empty")));
  }

  for (const [csvField, metadataField, csvText] of [
    [
      "queryPerformanceCsv",
      "queryRowCount",
      "Top queries,Clicks,cLiCkS,Impressions,Impressions,CTR,Position\njamula,1,0,1,0,100%,2\n",
    ],
    [
      "pagePerformanceCsv",
      "pageRowCount",
      "Top pages,Clicks,cLiCkS,Impressions,Impressions,CTR,Position\nhttps://jamula.net/,1,0,1,0,100%,2\n",
    ],
  ]) {
    const duplicateHeaderReport = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        [csvField]: csvText,
        performanceCoverage: { queryRowCount: 0, pageRowCount: 0, [metadataField]: 1 },
      })
    );
    assert.equal(duplicateHeaderReport.ok, false);
    assert.ok(duplicateHeaderReport.errors.some((msg) => msg.includes("duplicate header")));
  }

  for (const [csvField, metadataField, csvText, label] of [
    [
      "queryPerformanceCsv",
      "queryRowCount",
      "Top queries,Clicks,Impressions,CTR,Position\njamula,1,4,25%,2.5\n",
      "Queries",
    ],
    [
      "pagePerformanceCsv",
      "pageRowCount",
      "Top pages,Clicks,Impressions,CTR,Position\nhttps://jamula.net/,1,4,25%,2.5\n",
      "Pages",
    ],
  ]) {
    const contradictoryCoverageReport = await validateSearchConsoleSnapshot(
      createSearchConsoleSnapshot({
        [csvField]: csvText,
        performanceCoverage: { queryRowCount: 0, pageRowCount: 0, [metadataField]: 1 },
      })
    );
    assert.equal(contradictoryCoverageReport.ok, false);
    assert.ok(
      contradictoryCoverageReport.errors.some((msg) =>
        msg.includes(`${label}.csv reports positive clicks`)
      )
    );
    assert.ok(
      contradictoryCoverageReport.errors.some((msg) =>
        msg.includes(`${label}.csv reports positive impressions`)
      )
    );
  }

  const partialCoverageReport = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      performance: { clicks: 10, impressions: 100, position: 3.5 },
      queryPerformanceCsv: "Top queries,Clicks,Impressions,CTR,Position\njamula,1,4,25%,2.5\n",
      performanceCoverage: { queryRowCount: 1, pageRowCount: 0 },
    })
  );
  assert.equal(partialCoverageReport.ok, true, JSON.stringify(partialCoverageReport.errors));
  assert.equal(partialCoverageReport.status, "baseline-recorded");

  const futureDeclaredWindow = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      capturedOn: "2026-12-08",
      endDate: "2026-12-10",
    })
  );
  assert.equal(futureDeclaredWindow.ok, false);
  assert.ok(futureDeclaredWindow.errors.some((msg) => msg.includes("ends after capture date")));

  const futureCsvWindow = await validateSearchConsoleSnapshot(
    createSearchConsoleSnapshot({
      capturedOn: "2026-12-08",
      startDate: undefined,
      endDate: undefined,
      performance: undefined,
      performanceCsv:
        "Date,Clicks,Impressions,CTR,Position\n2026-12-09,0,0,0%,0\n2026-12-10,0,0,0%,0\n",
    })
  );
  assert.equal(futureCsvWindow.ok, false);
  assert.ok(futureCsvWindow.errors.some((msg) => msg.includes("ends after capture date")));

  const root = await mkdtemp(join(tmpdir(), "jamula-gsc-errors-"));
  try {
    const arrayJsonPath = join(root, "array.json");
    await writeFile(arrayJsonPath, "[]");
    assert.equal((await validateSearchConsoleSnapshot(arrayJsonPath)).ok, false);

    const bareCsvPath = join(root, "bare.csv");
    await writeFile(bareCsvPath, "Clicks,Impressions\n0,0\n");
    assert.equal((await validateSearchConsoleSnapshot(bareCsvPath)).ok, false);

    const noMetaDir = join(root, "no-meta");
    await mkdir(noMetaDir);
    assert.match(
      (await validateSearchConsoleSnapshot(noMetaDir)).errors[0],
      /must contain metadata\.json/
    );

    const noPerfDir = join(root, "no-perf");
    await mkdir(noPerfDir);
    await writeFile(join(noPerfDir, "metadata.json"), "{}");
    assert.match(
      (await validateSearchConsoleSnapshot(noPerfDir)).errors[0],
      /Dates\.csv, Performance\.csv, or metadata\.performance/
    );

    const metadataOnlyDir = join(root, "metadata-only");
    await mkdir(metadataOnlyDir);
    await writeFile(
      join(metadataOnlyDir, "metadata.json"),
      JSON.stringify(
        createSearchConsoleSnapshot({
          performance: { clicks: 0, impressions: 0, ctr: 0, position: null },
        })
      )
    );
    const metadataOnlyReport = await validateSearchConsoleSnapshot(metadataOnlyDir);
    assert.equal(metadataOnlyReport.ok, true, JSON.stringify(metadataOnlyReport.errors));
    assert.equal(metadataOnlyReport.status, "insufficient-evidence");

    const badDatesDir = join(root, "bad-dates");
    await mkdir(badDatesDir);
    await writeFile(
      join(badDatesDir, "metadata.json"),
      JSON.stringify({
        property: CANONICAL_GSC_PROPERTY,
        capturedOn: "2026-12-12",
        searchType: "Web",
        startDate: "2026-12-08",
        endDate: "2026-12-09",
        sitemapUrl: CANONICAL_SITEMAP_INDEX_URL,
        sitemapStatus: "Success",
        sitemapDiscoveredPages: EXPECTED_CANONICAL_SITEMAP_URLS.length,
        performanceCoverage: { queryRowCount: 0, pageRowCount: 0 },
        pages: createHealthyIndexingPages({ allIndexed: true }),
      })
    );
    await writeFile(
      join(badDatesDir, "Dates.csv"),
      "Date,Clicks,Impressions,CTR,Position\n2026-12-07,0,1,0%,2\n2026-12-09,0,1,0%,2\n"
    );
    const outOfWindow = await validateSearchConsoleSnapshot(badDatesDir);
    assert.equal(outOfWindow.ok, false);
    assert.ok(outOfWindow.errors.some((msg) => msg.includes("fall outside declared window")));

    await writeFile(
      join(badDatesDir, "Dates.csv"),
      "Date,Clicks,Impressions,CTR,Position\n2026-12-08,0,20,0%,2\n2026-12-08,0,20,0%,2\n"
    );
    const duplicateDateReport = await validateSearchConsoleSnapshot(badDatesDir);
    assert.equal(duplicateDateReport.ok, false);
    assert.ok(
      duplicateDateReport.errors.some((msg) => msg.includes("duplicate Date '2026-12-08'"))
    );

    await writeFile(
      join(badDatesDir, "Dates.csv"),
      "Clicks,Impressions,CTR,Position\n0,20,0%,2\n0,20,0%,2\n"
    );
    const multiSummaryReport = await validateSearchConsoleSnapshot(badDatesDir);
    assert.equal(multiSummaryReport.ok, false);
    assert.ok(multiSummaryReport.errors.some((msg) => msg.includes("exactly one aggregate row")));

    await writeFile(
      join(badDatesDir, "Dates.csv"),
      "Date,Clicks,Impressions,CTR,Position\nnot-a-date,0,1,0%,2\n"
    );
    assert.equal((await validateSearchConsoleSnapshot(badDatesDir)).ok, false);

    await writeFile(
      join(badDatesDir, "Dates.csv"),
      "Date,Clicks,Impressions,CTR,Position\n2026-12-08,0,0,0%,0\n"
    );
    await writeFile(
      join(badDatesDir, "Indexing.csv"),
      "URL,Indexed,Status\nhttps://jamula.net/,true,\n"
    );
    assert.equal((await validateSearchConsoleSnapshot(badDatesDir)).ok, false);

    await writeFile(
      join(badDatesDir, "Indexing.csv"),
      "URL,Indexed,Status\nhttps://jamula.net/,true,Indexed\n"
    );
    const partialIndexing = await validateSearchConsoleSnapshot(badDatesDir);
    assert.equal(partialIndexing.ok, false);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("MeasurementCli_DispatchesAuditSeoAndSearchConsoleFlags", async () => {
  let measured = 0;
  assert.equal(
    await runMeasurementCli([], {
      measure: async () => {
        measured++;
      },
    }),
    0
  );
  assert.equal(measured, 1);

  const realDist = fileURLToPath(new URL("../dist", import.meta.url));
  const auditLogs = [];
  assert.equal(
    await runMeasurementCli(["--audit-seo-dist", realDist], {
      log: (text) => auditLogs.push(JSON.parse(text)),
    }),
    0
  );
  assert.equal(auditLogs[0].status, "verified");

  const failedAuditLogs = [];
  assert.equal(
    await runMeasurementCli(["--audit-seo-dist", join(tmpdir(), "missing-seo-dist")], {
      log: (text) => failedAuditLogs.push(JSON.parse(text)),
    }),
    1
  );
  assert.equal(failedAuditLogs[0].status, "failed");

  const root = await mkdtemp(join(tmpdir(), "jamula-cli-gsc-"));
  try {
    const validSnap = join(root, "valid-gsc.json");
    await writeFile(
      validSnap,
      JSON.stringify(
        createSearchConsoleSnapshot({
          performance: { clicks: 0, impressions: 0, ctr: 0, position: null },
          pages: createHealthyIndexingPages({ allIndexed: false }),
        })
      )
    );
    const gscLogs = [];
    assert.equal(
      await runMeasurementCli(["--validate-gsc-export", validSnap], {
        log: (text) => gscLogs.push(JSON.parse(text)),
      }),
      0
    );
    assert.equal(gscLogs[0].status, "insufficient-evidence");

    assert.equal(
      await runMeasurementCli(["--validate-gsc-export", join(root, "missing.json")], {
        log: () => {},
      }),
      1
    );

    const cliPath = fileURLToPath(
      new URL("../scripts/measure-local-performance.mjs", import.meta.url)
    );
    const okProc = spawnSync(process.execPath, [cliPath, "--validate-gsc-export", validSnap], {
      encoding: "utf8",
    });
    assert.equal(okProc.status, 0);
    assert.equal(JSON.parse(okProc.stdout).status, "insufficient-evidence");

    const failProc = spawnSync(
      process.execPath,
      [cliPath, "--validate-gsc-export", join(root, "missing.json")],
      { encoding: "utf8" }
    );
    assert.equal(failProc.status, 1);

    await assert.rejects(runMeasurementCli(["--unknown-flag"]), /Usage:/);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
