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

function nestedSelector(depth) {
  return `${":not(".repeat(depth)}a${")".repeat(depth)}`;
}

function nestedAst(depth) {
  let ast = [[{ type: cssWhat.SelectorType.Tag, name: "a", namespace: null }]];
  for (let index = 0; index < depth; index++) {
    ast = [[{ type: cssWhat.SelectorType.Pseudo, name: "not", data: ast }]];
  }
  return ast;
}

test("SVGO and css-select resolve the same patched parser with unchanged token APIs", () => {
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

test("css-what serializes a deeply nested selector AST without overflowing (Dependabot #45)", () => {
  const depth = 10000;
  assert.equal(cssWhat.stringify(nestedAst(depth)), nestedSelector(depth));
});

test("css-what parses a deeply nested selector without overflowing (Dependabot #46)", () => {
  const depth = 10000;
  let ast = cssWhat.parse(nestedSelector(depth));
  for (let index = 0; index < depth; index++) {
    assert.equal(ast.length, 1);
    assert.equal(ast[0].length, 1);
    assert.equal(ast[0][0].type, cssWhat.SelectorType.Pseudo);
    assert.equal(ast[0][0].name, "not");
    ast = ast[0][0].data;
  }
  assert.deepEqual(ast, [[{ type: "tag", name: "a", namespace: null }]]);
});

test("css-what preserves escaped delimiters and rejects raw CSS rule boundaries (Dependabot #47)", () => {
  const escaped = String.raw`.scope\{\} body`;
  const parsed = cssWhat.parse(escaped);
  assert.equal(cssWhat.stringify(parsed), escaped);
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
  assert.throws(() => cssWhat.parse(".scope }body{color:red}x"), /Unmatched selector/);
  assert.equal(cssWhat.stringify(cssWhat.parse('[data-x="a,b"]')), '[data-x="a,b"]');
});

test("SVGO and css-select still match selectors and optimize SVG styles through both module formats", async () => {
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
  assert.equal(typeof cssSelect.selectOne, "function");
  assert.equal(typeof cssSelect.selectAll, "function");
  assert.equal(typeof cssSelect.is, "function");
});
