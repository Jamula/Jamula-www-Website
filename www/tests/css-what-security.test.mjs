import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";

const require = createRequire(new URL("../package.json", import.meta.url));
const astroRequire = createRequire(require.resolve("astro/package.json"));
const svgoRequire = createRequire(astroRequire.resolve("svgo"));
const cssSelectRequire = createRequire(svgoRequire.resolve("css-select"));
const svgo = svgoRequire("svgo");
const cssSelect = cssSelectRequire("css-select");
const cssWhat = svgoRequire("css-what");
const parserVersion = svgoRequire("css-what/package.json").version;

test("SVGO and css-select resolve the same parser and expose the baseline token APIs", () => {
  assert.equal(cssSelectRequire.resolve("css-what"), svgoRequire.resolve("css-what"));
  assert.equal(svgoRequire("css-what"), cssSelectRequire("css-what"));
  assert.deepEqual(Object.keys(cssWhat).sort(), [
    "AttributeAction",
    "IgnoreCaseMode",
    "SelectorType",
    "isTraversal",
    "parse",
    "stringify",
  ]);
  assert.deepEqual(cssWhat.SelectorType, {
    Attribute: "attribute",
    Pseudo: "pseudo",
    PseudoElement: "pseudo-element",
    Tag: "tag",
    Universal: "universal",
    Adjacent: "adjacent",
    Child: "child",
    Descendant: "descendant",
    Parent: "parent",
    Sibling: "sibling",
    ColumnCombinator: "column-combinator",
  });
  assert.deepEqual(cssWhat.AttributeAction, {
    Any: "any",
    Element: "element",
    End: "end",
    Equals: "equals",
    Exists: "exists",
    Hyphen: "hyphen",
    Not: "not",
    Start: "start",
  });
  assert.deepEqual(cssWhat.IgnoreCaseMode, {
    Unknown: null,
    QuirksMode: "quirks",
    IgnoreCase: true,
    CaseSensitive: false,
  });
  assert.equal(cssWhat.isTraversal({ type: cssWhat.SelectorType.Child }), true);
  assert.equal(cssWhat.isTraversal({ type: cssWhat.SelectorType.Tag }), false);
});

test("css-what parses escaped delimiters and serializes baseline selectors", () => {
  const escaped = String.raw`.scope\{\} body`;
  const parsed = cssWhat.parse(escaped);
  assert.deepEqual(parsed, [
    [
      {
        type: "attribute",
        name: "class",
        action: "element",
        value: "scope{}",
        namespace: null,
        ignoreCase: "quirks",
      },
      { type: "descendant" },
      { type: "tag", name: "body", namespace: null },
    ],
  ]);
  assert.equal(cssWhat.stringify(cssWhat.parse(".scope body")), ".scope body");
  assert.equal(cssWhat.stringify(cssWhat.parse('[data-x="a,b"]')), '[data-x="a,b"]');
});

test("patched css-what handles nested selectors and escapes structural delimiters", (t) => {
  const [major, minor] = parserVersion.split(".").map(Number);
  if (major < 8 || (major === 8 && minor < 1)) {
    t.skip(`css-what@${parserVersion} is vulnerable; advisory checks await a compatible fix`);
    return;
  }

  const selector = ":not(".repeat(10_000) + "a" + ")".repeat(10_000);
  assert.equal(cssWhat.stringify(cssWhat.parse(selector)), selector);

  const escaped = String.raw`.scope\{\} body`;
  assert.equal(cssWhat.stringify(cssWhat.parse(escaped)), escaped);
  assert.throws(() => cssWhat.parse(".scope }body{color:red}x"));
});

test("SVGO matches selectors and optimizes SVG styles through ESM and CommonJS", async () => {
  const svg =
    '<svg xmlns="http://www.w3.org/2000/svg"><style>.shape { fill: red } [data-state="ready"] > rect { stroke: blue }</style><g data-state="ready"><rect id="target" class="shape" width="10" height="10"/><circle class="shape" r="3"/></g></svg>';
  const esm = await import("svgo");
  for (const api of [svgo, esm]) {
    const output = api.optimize(svg, { plugins: ["inlineStyles"] }).data;
    assert.match(output, /<rect[^>]*id="target"[^>]*style="stroke:blue"/);
    assert.match(output, /<circle[^>]*class="shape"[^>]*\/>/);
    assert.doesNotMatch(output, /<circle[^>]*style=/);

    api.optimize(svg, {
      plugins: [
        {
          name: "verify-selector-api",
          fn: (root) => {
            assert.equal(api.querySelector(root, "g > rect.shape").attributes.id, "target");
            assert.deepEqual(
              api.querySelectorAll(root, ":is(rect, circle).shape").map((node) => node.name),
              ["rect", "circle"]
            );
            assert.equal(api.querySelector(root, '[data-state="ready"] > circle').name, "circle");
            assert.equal(api.querySelector(root, "circle + rect"), null);
            assert.equal(api.querySelector(root, "rect + circle").name, "circle");
          },
        },
      ],
    });
  }
});

test("css-select matches selectors through ESM and CommonJS", async () => {
  const esm = await import("css-select");
  const rect = {
    type: "tag",
    name: "rect",
    attribs: { class: "shape", id: "target" },
    children: [],
  };
  for (const api of [cssSelect, esm]) {
    assert.equal(typeof api.selectOne, "function");
    assert.equal(typeof api.selectAll, "function");
    assert.equal(api.is(rect, "rect.shape"), true);
    assert.equal(api.is(rect, "circle.shape"), false);
    assert.equal(api.compile("#target")(rect), true);
  }
});
