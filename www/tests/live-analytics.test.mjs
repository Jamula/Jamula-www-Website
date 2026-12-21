import assert from "node:assert/strict";
import test from "node:test";
import {
  interceptTraffic,
  preflightRelease,
  verifyOriginScenarios,
} from "./live-analytics.browser.mjs";

const origins = [
  "https://jamula.net",
  "https://www.jamula.net",
  "https://jamula.com",
  "https://www.jamula.com",
];
const expected = {
  version: "2.3.4",
  revision: "a".repeat(40),
  run: "98765432101",
  attempt: "2",
};
const env = {
  JAMULA_LIVE_ANALYTICS_ACK: "1",
  ...Object.fromEntries(
    Object.entries(expected).map(([field, value]) => [
      `JAMULA_LIVE_ANALYTICS_${field.toUpperCase()}`,
      value,
    ])
  ),
};

test("refuses missing approval, single-origin overrides and malformed release evidence before fetching", async () => {
  const invalid = {
    ACK: ["true"],
    ORIGIN: [origins[0]],
    VERSION: [undefined, "v2.3.4", "02.3.4", "2.3", "2.3.4\n"],
    REVISION: [undefined, "a".repeat(39), "g".repeat(40), "A".repeat(40)],
    RUN: [undefined, "0", "09", "1e10"],
    ATTEMPT: [undefined, "0", "-1", " 2"],
  };
  await assert.rejects(preflightRelease({}, assert.fail), /JAMULA_LIVE_ANALYTICS_ACK/);
  for (const [field, values] of Object.entries(invalid)) {
    const name = `JAMULA_LIVE_ANALYTICS_${field}`;
    for (const value of values) {
      await assert.rejects(
        preflightRelease({ ...env, [name]: value }, assert.fail),
        new RegExp(name)
      );
    }
  }
});

test("requires all four HTTPS origins to serve the independently supplied identity", async () => {
  const urls = [];
  const identity = await preflightRelease(env, async (url, options) => {
    urls.push(new URL(url));
    assert.equal(options.redirect, "error");
    assert.equal(options.cache, "no-store");
    assert.equal(options.headers["Cache-Control"], "no-cache");
    return Response.json(expected);
  });
  assert.deepEqual(
    urls.map((url) => url.origin + url.pathname),
    origins.map((origin) => `${origin}/release.json`)
  );
  assert.deepEqual(
    urls.map((url) => url.searchParams.get("run")),
    Array(origins.length).fill("98765432101-2")
  );
  assert.ok(urls.every((url) => /^[0-9a-f-]{36}$/.test(url.searchParams.get("check"))));
  assert.equal(new Set(urls.map((url) => url.searchParams.get("check"))).size, origins.length);
  assert.deepEqual(identity, expected);
});

test("rejects a stale or malformed fourth origin even when the other three match", async () => {
  const mismatches = [
    Response.json({ ...expected, version: "2.3.3" }),
    Response.json({ ...expected, revision: "b".repeat(40) }),
    Response.json({ ...expected, run: "98765432100" }),
    Response.json({ ...expected, attempt: "1" }),
    Response.json({ ...expected, attempt: 2 }),
    Response.json({ ...expected, revision: undefined }),
    Response.json({ ...expected, unapproved: true }),
    Response.json(null),
    new Response("not JSON"),
    new Response(null, { status: 404 }),
  ];
  for (const mismatch of mismatches) {
    const visited = [];
    await assert.rejects(
      preflightRelease(env, async (url) => {
        const origin = new URL(url).origin;
        visited.push(origin);
        return origin === origins.at(-1) ? mismatch : Response.json(expected);
      }),
      /Release preflight failed for https:\/\/www\.jamula\.com\/release\.json/
    );
    assert.deepEqual(visited, origins);
  }
});

test("revalidates full origin identity immediately before and after scenarios", async () => {
  const events = [];
  await verifyOriginScenarios(
    origins[0],
    expected,
    async () => events.push("scenarios"),
    async (_url, options) => {
      assert.equal(options.headers["Cache-Control"], "no-cache");
      events.push("identity");
      return Response.json(expected);
    }
  );
  assert.deepEqual(events, ["identity", "scenarios", "identity"]);
});

test("fails when origin identity drifts during its scenarios", async () => {
  const events = [];
  let checks = 0;
  await assert.rejects(
    verifyOriginScenarios(
      origins[0],
      expected,
      async () => events.push("scenarios"),
      async () => {
        checks += 1;
        events.push("identity");
        return Response.json(checks === 1 ? expected : { ...expected, revision: "b".repeat(40) });
      }
    ),
    /Release identity revalidation failed after scenarios for https:\/\/jamula\.net/
  );
  assert.deepEqual(events, ["identity", "scenarios", "identity"]);
});

test("does not run scenarios when origin identity drifted before them", async () => {
  let scenariosRan = false;
  await assert.rejects(
    verifyOriginScenarios(
      origins[0],
      expected,
      async () => {
        scenariosRan = true;
      },
      async () => Response.json({ ...expected, attempt: "1" })
    ),
    /Release identity revalidation failed before scenarios for https:\/\/jamula\.net/
  );
  assert.equal(scenariosRan, false);
});

test("rechecks release identity after a scenario fails and preserves both failures on drift", async () => {
  const scenarioError = new Error("consent scenario failed");
  for (const drift of [false, true]) {
    const events = [];
    await assert.rejects(
      verifyOriginScenarios(
        origins[0],
        expected,
        async () => {
          events.push("scenario failure");
          throw scenarioError;
        },
        async () => {
          events.push("identity");
          return Response.json(
            drift && events.length === 3 ? { ...expected, run: "98765432102" } : expected
          );
        }
      ),
      (error) => {
        if (!drift) return error === scenarioError;
        assert.ok(error instanceof AggregateError);
        assert.equal(error.errors.length, 2);
        assert.equal(error.errors[0], scenarioError);
        assert.match(
          error.errors[1].message,
          /Release identity revalidation failed after scenarios/
        );
        return true;
      }
    );
    assert.deepEqual(events, ["identity", "scenario failure", "identity"]);
  }
});

test("only same-origin requests continue; Google tag and collection never reach the network", async () => {
  const traffic = { tagRequests: [], collections: [], unexpectedExternal: [] };
  const origin = origins[0];
  const handle = interceptTraffic(origin, traffic);
  const calls = [];
  const route = (url) => ({
    request: () => ({ url: () => url, postData: () => null, method: () => "GET" }),
    continue: async () => calls.push("continue"),
    fulfill: async (response) => calls.push(response),
    abort: async (reason) => calls.push(reason),
  });
  const tag = "https://www.googletagmanager.com/gtag/js?id=fixture";
  await handle(route(`${origin}/script.js`));
  await handle(route(tag));
  await interceptTraffic(origin, traffic, true)(route(tag));
  await handle(route("https://www.google-analytics.com/g/collect"));
  await handle(route("https://region1.google-analytics.com/g/collect"));
  await handle(route("https://google-analytics.com/g/collect"));
  assert.equal(calls[0], "continue");
  assert.equal(calls[1].status, 200);
  assert.match(calls[1].body, /^\/\*[^]*\*\/$/);
  assert.deepEqual(calls.slice(2), Array(4).fill("blockedbyclient"));
  assert.deepEqual(traffic.tagRequests, [tag, tag]);
  assert.equal(traffic.collections.length, 2);
  assert.deepEqual(traffic.unexpectedExternal, ["https://google-analytics.com/g/collect"]);
});
