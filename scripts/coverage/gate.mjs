import { mkdir, readFile, writeFile } from "node:fs/promises";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const require = createRequire(
  new URL("../../www/package.json", import.meta.url),
);
const { SaxesParser } = require("saxes");

const inventoryPath = fileURLToPath(
  new URL("./inventory.json", import.meta.url),
);
const repositoryRoot = fileURLToPath(new URL("../../", import.meta.url));
const COUNT_KEYS = [
  "linesCovered",
  "linesValid",
  "branchesCovered",
  "branchesValid",
];
const MONITOR_METADATA_PATH = "scripts/monitor/InternalsVisibleTo.cs";
const MONITOR_METADATA_KIND = "monitor-friend-assembly";
// Deliberately accept only this declaration, not general C# or attribute arguments.
const MONITOR_METADATA_PATTERN =
  /^[ \t\r\n]*using System\.Runtime\.CompilerServices;[ \t\r\n]*\[assembly:[ \t\r\n]*InternalsVisibleTo\("JamulaMonitor\.Tests"\)\][ \t\r\n]*(?![\s\S])/;
const ASTRO_DECLARATIVE_KIND = "astro-template";
const WORKFLOW_DECLARATIVE_KIND = "github-actions-workflow";
const ALLOWED_ASTRO_SCRIPTS = [
  '<script is:inline type="module" src="/analytics-consent.js"></script>',
  '<script type="application/ld+json" set:html={structuredDataJson} />',
];

function hasAsciiPrefixIgnoreCase(value, prefix, startIndex) {
  if (startIndex + prefix.length > value.length) return false;
  for (let offset = 0; offset < prefix.length; offset++) {
    let code = value.charCodeAt(startIndex + offset);
    if (code >= 65 && code <= 90) code += 32;
    if (code !== prefix.charCodeAt(offset)) return false;
  }
  return true;
}

function isValidAstroTemplateContent(content) {
  if (typeof content !== "string" || content.trim().length === 0) return false;
  const normalized = content.replaceAll("\r\n", "\n");
  let index = 0;
  while ((index = normalized.indexOf("<", index)) !== -1) {
    if (hasAsciiPrefixIgnoreCase(normalized, "<script", index)) {
      const matched = ALLOWED_ASTRO_SCRIPTS.find((allowed) =>
        normalized.startsWith(allowed, index),
      );
      if (!matched) return false;
      index += matched.length;
      continue;
    }
    if (hasAsciiPrefixIgnoreCase(normalized, "</script", index)) {
      return false;
    }
    index += 1;
  }
  return true;
}

function isValidWorkflowDeclarativeContent(content) {
  return (
    typeof content === "string" &&
    content.trim().length > 0 &&
    /^name:\s+\S/m.test(content) &&
    /^on:\s*(?:\S|\r?\n)/m.test(content) &&
    /^jobs:\r?\n/m.test(content)
  );
}

function parseCobertura(xml) {
  const classes = [];
  const sources = [];
  const stack = [];
  let currentClass;
  let currentSource;
  let currentPackage;
  const parser = new SaxesParser();
  parser.on("opentag", (tag) => {
    const parent = stack.at(-1);
    if (stack.length === 0 && tag.name !== "coverage") {
      throw new Error("missing Cobertura coverage root.");
    }
    if (tag.name === "source" && parent === "sources") {
      currentSource = "";
    } else if (tag.name === "package") {
      currentPackage = tag.attributes.name;
    } else if (tag.name === "class") {
      if (currentClass) throw new Error("nested Cobertura classes.");
      if (!tag.attributes.filename) throw new Error("class has no filename.");
      currentClass = {
        filename: tag.attributes.filename,
        name: tag.attributes.name,
        package: currentPackage,
        lines: [],
      };
    } else if (
      tag.name === "line" &&
      currentClass &&
      parent === "lines" &&
      stack.at(-2) === "class"
    ) {
      const line = tag.attributes;
      const hits = Number(line.hits);
      if (!/^\d+$/.test(line.hits ?? "") || !Number.isSafeInteger(hits)) {
        throw new Error("invalid line hit count.");
      }

      let branchCovered = 0;
      let branchValid = 0;
      if (line.branch?.toLowerCase() === "true") {
        const coverage = /\((\d+)\/(\d+)\)/.exec(
          line["condition-coverage"] ?? "",
        );
        if (!coverage) {
          throw new Error("branch line has no condition counts.");
        }
        branchCovered = Number(coverage[1]);
        branchValid = Number(coverage[2]);
        if (
          !Number.isSafeInteger(branchCovered) ||
          !Number.isSafeInteger(branchValid) ||
          branchCovered < 0 ||
          branchValid <= 0 ||
          branchCovered > branchValid
        ) {
          throw new Error("invalid branch condition counts.");
        }
      }
      currentClass.lines.push({
        number: /^\d+$/.test(line.number ?? "")
          ? Number(line.number)
          : undefined,
        covered: hits > 0,
        branchCovered,
        branchValid,
      });
    }
    stack.push(tag.name);
  });
  const appendSourceText = (text) => {
    if (currentSource !== undefined) currentSource += text;
  };
  parser.on("text", appendSourceText);
  parser.on("cdata", appendSourceText);
  parser.on("closetag", (tag) => {
    if (tag.name === "source" && currentSource !== undefined) {
      if (currentSource.trim()) sources.push(currentSource.trim());
      currentSource = undefined;
    } else if (tag.name === "class") {
      if (currentClass.lines.length === 0) {
        throw new Error("class has no executable line entries.");
      }
      classes.push(currentClass);
      currentClass = undefined;
    } else if (tag.name === "package") {
      currentPackage = undefined;
    }
    stack.pop();
  });
  try {
    parser.write(xml).close();
  } catch (error) {
    throw new Error(`invalid Cobertura XML: ${error.message}`);
  }
  if (classes.length === 0) {
    throw new Error("no Cobertura class measurements.");
  }
  return { classes, sources };
}

function sourcePath(value) {
  if (/^file:/i.test(value)) {
    const url = new URL(value);
    if (url.search || url.hash)
      throw new Error("file URL has a query or fragment.");
    const pathname = decodeURIComponent(url.pathname);
    value =
      url.hostname && url.hostname !== "localhost"
        ? `//${url.hostname}${pathname}`
        : pathname.replace(/^\/([A-Za-z]:\/)/, "$1");
  }
  value = value.replaceAll("\\", "/");
  const windows = /^[A-Za-z]:\//.test(value) || value.startsWith("//");
  const api = windows ? path.win32 : path.posix;
  if (!windows && value.includes(":")) {
    throw new Error(`unsupported or drive-relative source path: ${value}`);
  }
  const normalized = api.normalize(value).replaceAll("\\", "/");
  return {
    value: windows ? normalized.toLowerCase() : normalized,
    windows,
    absolute: api.isAbsolute(value),
  };
}

function resolveSource(value, root) {
  const parsed = sourcePath(value);
  if (parsed.absolute && parsed.windows !== root.windows) {
    throw new Error(`source path is on a different filesystem: ${value}`);
  }
  const api = root.windows ? path.win32 : path.posix;
  const resolved = sourcePath(api.resolve(root.value, parsed.value));
  const relative = api
    .relative(root.value, resolved.value)
    .replaceAll("\\", "/");
  if (
    relative === ".." ||
    relative.startsWith("../") ||
    api.isAbsolute(relative)
  ) {
    throw new Error(`source path is outside repository root: ${value}`);
  }
  return resolved;
}

function attributeClass(filename, sources, root) {
  const parsed = sourcePath(filename);
  // Absolute class filenames already identify their source; roots only qualify relative filenames.
  const candidates =
    parsed.absolute || sources.length === 0
      ? [resolveSource(filename, root).value]
      : sources.map((source) => {
          const sourceRoot = resolveSource(source, root);
          const api = root.windows ? path.win32 : path.posix;
          return resolveSource(
            api.resolve(sourceRoot.value, parsed.value),
            root,
          ).value;
        });
  if (new Set(candidates).size !== 1) {
    throw new Error(`ambiguous source roots for: ${filename}`);
  }
  return candidates[0];
}

function emptyCounts() {
  return {
    linesCovered: 0,
    linesValid: 0,
    branchesCovered: 0,
    branchesValid: 0,
  };
}

function addClass(counts, measuredClass) {
  for (const line of measuredClass.lines) {
    counts.linesValid++;
    if (line.covered) counts.linesCovered++;
    counts.branchesCovered += line.branchCovered;
    counts.branchesValid += line.branchValid;
  }
}

function selectCompiledSourceClasses(classes, rule, componentErrors, source) {
  const expectedModules = rule.modules;
  const actualModules = [
    ...new Set(classes.map((item) => item.package)),
  ].sort();
  if (
    actualModules.length !== expectedModules.length ||
    [...expectedModules]
      .sort()
      .some((module, index) => module !== actualModules[index])
  ) {
    componentErrors.push(
      `compiled source module identities do not match inventory: ${source}`,
    );
    return undefined;
  }

  const moduleClasses = new Map();
  for (const module of expectedModules) {
    const entries = classes.filter((item) => item.package === module);
    if (
      entries.some((item) => typeof item.name !== "string" || !item.name) ||
      new Set(entries.map((item) => item.name)).size !== entries.length
    ) {
      componentErrors.push(
        `compiled source class identities are missing or duplicated: ${source} (${module})`,
      );
      return undefined;
    }
    moduleClasses.set(module, entries);
  }

  const canonical = moduleClasses.get(expectedModules[0]);
  const canonicalNames = canonical.map((item) => item.name).sort();
  for (const module of expectedModules) {
    const entries = moduleClasses.get(module);
    if (
      entries.length !== canonical.length ||
      entries
        .map((item) => item.name)
        .sort()
        .some((name, index) => name !== canonicalNames[index])
    ) {
      componentErrors.push(
        `compiled source class sets differ between modules: ${source}`,
      );
      return undefined;
    }
    for (const item of entries) {
      if (
        item.lines.some(
          (line) => !Number.isSafeInteger(line.number) || line.number < 1,
        ) ||
        new Set(item.lines.map((line) => line.number)).size !==
          item.lines.length
      ) {
        componentErrors.push(
          `compiled source line identities are missing or duplicated: ${source} (${module}/${item.name})`,
        );
        return undefined;
      }
      if (
        rule.requireNoBranches &&
        item.lines.some((line) => line.branchValid !== 0)
      ) {
        componentErrors.push(
          `compiled source unexpectedly contains branches: ${source} (${module}/${item.name})`,
        );
        return undefined;
      }
      const peer = canonical.find((candidate) => candidate.name === item.name);
      const signature = (candidate) =>
        JSON.stringify(
          [...candidate.lines]
            .sort((left, right) => left.number - right.number)
            .map(({ number, covered, branchCovered, branchValid }) => ({
              number,
              covered,
              branchCovered,
              branchValid,
            })),
        );
      if (signature(item) !== signature(peer)) {
        componentErrors.push(
          `compiled source class line or branch identities differ between modules: ${source} (${item.name})`,
        );
        return undefined;
      }
    }
  }
  return canonical;
}

function percentage(covered, valid) {
  return valid > 0 ? Number(((covered / valid) * 100).toFixed(2)) : null;
}

function summarize(
  counts,
  lineThresholdPercent,
  branchThresholdPercent,
  enforceThresholds,
) {
  const linePercent = percentage(counts.linesCovered, counts.linesValid);
  const branchPercent = percentage(
    counts.branchesCovered,
    counts.branchesValid,
  );
  return {
    ...counts,
    linePercent,
    branchPercent,
    passed:
      linePercent !== null &&
      (!enforceThresholds ||
        (branchPercent !== null &&
          counts.linesCovered * 100 >=
            counts.linesValid * lineThresholdPercent &&
          counts.branchesCovered * 100 >=
            counts.branchesValid * branchThresholdPercent)),
  };
}

export function evaluateCoverage(
  inventory,
  reports,
  rootPath = repositoryRoot,
  sourceContents = new Map(),
  nativeSources,
) {
  const enforceThresholds = nativeSources === undefined;
  const root = sourcePath(rootPath);
  if (!root.absolute)
    throw new Error("Repository root must be an absolute path.");
  const errors = [];
  const lineThresholdPercent =
    inventory?.lineThresholdPercent ?? inventory?.thresholdPercent;
  const branchThresholdPercent =
    inventory?.branchThresholdPercent ?? inventory?.thresholdPercent;
  if (
    inventory?.schemaVersion !== 2 ||
    !Number.isFinite(lineThresholdPercent) ||
    lineThresholdPercent <= 0 ||
    !Number.isFinite(branchThresholdPercent) ||
    branchThresholdPercent <= 0 ||
    !Array.isArray(inventory.components) ||
    !Array.isArray(inventory.excludedSources)
  ) {
    throw new Error("Coverage inventory has an unsupported or invalid schema.");
  }
  if (!(sourceContents instanceof Map)) {
    throw new Error("Metadata source contents must be a Map.");
  }

  const seenComponents = new Set();
  const seenSources = new Set();
  const exclusions = inventory.excludedSources;
  const aggregateCounts = emptyCounts();
  const components = [];

  for (const component of inventory.components) {
    if (
      !component?.id ||
      seenComponents.has(component.id) ||
      !Array.isArray(component.sources) ||
      !Array.isArray(component.reports) ||
      !component.sourceReports ||
      typeof component.sourceReports !== "object" ||
      Array.isArray(component.sourceReports) ||
      !Array.isArray(component.compiledSources ?? []) ||
      !Array.isArray(component.validatedMetadata ?? []) ||
      !Array.isArray(component.validatedDeclarative ?? []) ||
      !Array.isArray(component.unmeasured ?? [])
    ) {
      throw new Error("Coverage inventory contains an invalid component.");
    }
    seenComponents.add(component.id);

    const componentCounts = emptyCounts();
    const componentErrors = [];
    const measuredSources = [];
    const loadedReports = [];
    const validatedMetadata = [];
    const validatedDeclarative = [];
    for (const [source, reportPath] of Object.entries(
      component.sourceReports,
    )) {
      if (
        !component.sources.includes(source) ||
        typeof reportPath !== "string" ||
        !component.reports.includes(reportPath)
      ) {
        componentErrors.push(`invalid source-to-report binding: ${source}`);
      }
    }
    for (const source of component.sources) {
      if (!Object.hasOwn(component.sourceReports, source)) {
        componentErrors.push(`missing source-to-report binding: ${source}`);
      }
    }
    const compiledSources = new Map();
    const invalidCompiledSources = new Set();
    const sourceIdentities = new Set(
      component.sources.map((source) => resolveSource(source, root).value),
    );
    for (const compiledSource of component.compiledSources ?? []) {
      let identity;
      if (typeof compiledSource?.path === "string") {
        identity = resolveSource(compiledSource.path, root).value;
      }
      const modules = compiledSource?.modules;
      const invalid =
        !identity ||
        !sourceIdentities.has(identity) ||
        compiledSources.has(identity) ||
        !Array.isArray(modules) ||
        modules.length === 0 ||
        modules.some(
          (module) => typeof module !== "string" || !module.trim(),
        ) ||
        new Set(modules).size !== modules.length ||
        (compiledSource.requireNoBranches !== undefined &&
          typeof compiledSource.requireNoBranches !== "boolean") ||
        (modules.length > 1 && compiledSource.requireNoBranches !== true);
      if (invalid) {
        componentErrors.push(
          "invalid compiled source identity classification.",
        );
        if (identity) invalidCompiledSources.add(identity);
        continue;
      }
      compiledSources.set(identity, compiledSource);
    }
    if (
      component.id === "monitor" &&
      !(component.validatedMetadata ?? []).some(
        (metadata) => metadata?.path === MONITOR_METADATA_PATH,
      )
    ) {
      componentErrors.push(
        `missing metadata classification: ${MONITOR_METADATA_PATH}`,
      );
    }
    for (const metadata of component.validatedMetadata ?? []) {
      if (
        component.id !== "monitor" ||
        metadata?.path !== MONITOR_METADATA_PATH ||
        metadata.kind !== MONITOR_METADATA_KIND ||
        typeof metadata.reason !== "string" ||
        !metadata.reason.trim()
      ) {
        componentErrors.push("unsupported metadata classification.");
        continue;
      }
      const metadataIdentity = resolveSource(metadata.path, root).value;
      const expectedMetadataIdentity = resolveSource(
        MONITOR_METADATA_PATH,
        root,
      ).value;
      if (
        metadataIdentity !== expectedMetadataIdentity ||
        seenSources.has(metadataIdentity) ||
        inventory.components.some((item) => {
          const assignedSources = Array.isArray(item.sources)
            ? item.sources
            : [];
          const declarativeSources = Array.isArray(item.validatedDeclarative)
            ? item.validatedDeclarative
            : [];
          const unmeasuredSources = Array.isArray(item.unmeasured)
            ? item.unmeasured
            : [];
          return (
            assignedSources.some(
              (source) =>
                resolveSource(source, root).value === metadataIdentity,
            ) ||
            declarativeSources.some(
              (source) =>
                typeof source?.path === "string" &&
                resolveSource(source.path, root).value === metadataIdentity,
            ) ||
            unmeasuredSources.some(
              (source) =>
                resolveSource(source.path, root).value === metadataIdentity,
            )
          );
        }) ||
        exclusions.some(
          (source) =>
            resolveSource(source.path, root).value === metadataIdentity,
        )
      ) {
        componentErrors.push(
          `metadata source is assigned more than once: ${metadata.path}`,
        );
        continue;
      }
      seenSources.add(metadataIdentity);
      const content = sourceContents.get(MONITOR_METADATA_PATH);
      if (
        typeof content !== "string" ||
        !MONITOR_METADATA_PATTERN.test(content)
      ) {
        componentErrors.push(
          `metadata content is missing or unsupported: ${metadata.path}`,
        );
        continue;
      }
      validatedMetadata.push({ ...metadata, validated: true });
    }
    for (const declarative of component.validatedDeclarative ?? []) {
      const validAstro =
        component.id === "website-browser" &&
        declarative?.kind === ASTRO_DECLARATIVE_KIND &&
        typeof declarative.path === "string" &&
        /^www\/src\/.+\.astro$/.test(declarative.path);
      const validWorkflow =
        component.id === "github-automation" &&
        declarative?.kind === WORKFLOW_DECLARATIVE_KIND &&
        typeof declarative.path === "string" &&
        /^\.github\/workflows\/[a-z0-9-]+\.ya?ml$/.test(declarative.path);
      if (
        (!validAstro && !validWorkflow) ||
        typeof declarative?.reason !== "string" ||
        !declarative.reason.trim()
      ) {
        componentErrors.push("unsupported declarative classification.");
        continue;
      }
      const declarativeIdentity = resolveSource(declarative.path, root).value;
      if (
        seenSources.has(declarativeIdentity) ||
        inventory.components.some((item) => {
          const assignedSources = Array.isArray(item.sources)
            ? item.sources
            : [];
          const unmeasuredSources = Array.isArray(item.unmeasured)
            ? item.unmeasured
            : [];
          return (
            assignedSources.some(
              (source) =>
                resolveSource(source, root).value === declarativeIdentity,
            ) ||
            unmeasuredSources.some(
              (source) =>
                resolveSource(source.path, root).value === declarativeIdentity,
            )
          );
        }) ||
        exclusions.some(
          (source) =>
            resolveSource(source.path, root).value === declarativeIdentity,
        )
      ) {
        componentErrors.push(
          `declarative source is assigned more than once: ${declarative.path}`,
        );
        continue;
      }
      seenSources.add(declarativeIdentity);
      const content = sourceContents.get(declarative.path);
      const validContent = validAstro
        ? isValidAstroTemplateContent(content)
        : isValidWorkflowDeclarativeContent(content);
      if (!validContent) {
        componentErrors.push(
          `declarative content is missing or unsupported: ${declarative.path}`,
        );
        continue;
      }
      validatedDeclarative.push({ ...declarative, validated: true });
    }
    for (const reportPath of component.reports) {
      const xml = reports.get(reportPath);
      if (typeof xml !== "string" || xml.trim().length === 0) {
        componentErrors.push(`missing report: ${reportPath}`);
        continue;
      }
      try {
        const parsed = parseCobertura(xml);
        loadedReports.push({
          path: reportPath,
          classes: parsed.classes.map((item) => ({
            ...item,
            source: attributeClass(item.filename, parsed.sources, root),
          })),
        });
      } catch (error) {
        componentErrors.push(`${reportPath}: ${error.message}`);
      }
    }

    for (const source of component.sources) {
      const resolvedSource = resolveSource(source, root).value;
      if (seenSources.has(resolvedSource)) {
        componentErrors.push(`source is assigned more than once: ${source}`);
        continue;
      }
      seenSources.add(resolvedSource);

      const expectedReport = component.sourceReports[source];
      const report = loadedReports.find((item) => item.path === expectedReport);
      if (!report) {
        componentErrors.push(`missing source measurement: ${source}`);
        continue;
      }
      const classes = report.classes.filter(
        (item) => item.source === resolvedSource,
      );
      if (classes.length === 0) {
        componentErrors.push(`missing source measurement: ${source}`);
        continue;
      }

      if (invalidCompiledSources.has(resolvedSource)) continue;
      const compiledSource = compiledSources.get(resolvedSource);
      const sourceClasses = compiledSource
        ? selectCompiledSourceClasses(
            classes,
            compiledSource,
            componentErrors,
            source,
          )
        : classes;
      if (!sourceClasses) continue;

      const sourceCounts = emptyCounts();
      for (const measuredClass of sourceClasses) {
        addClass(sourceCounts, measuredClass);
      }
      nativeSources?.set(
        source,
        sourceClasses.flatMap((measuredClass) => measuredClass.lines),
      );
      Object.assign(sourceCounts, {
        path: source,
        linePercent: percentage(
          sourceCounts.linesCovered,
          sourceCounts.linesValid,
        ),
        branchPercent: percentage(
          sourceCounts.branchesCovered,
          sourceCounts.branchesValid,
        ),
      });
      if (compiledSource) {
        sourceCounts.compiledModules = compiledSource.modules;
      }
      for (const key of COUNT_KEYS) {
        componentCounts[key] += sourceCounts[key];
      }
      measuredSources.push(sourceCounts);
    }

    for (const report of loadedReports) {
      for (const measuredClass of report.classes) {
        const source = component.sources.find(
          (item) => measuredClass.source === resolveSource(item, root).value,
        );
        if (source) {
          const expectedReport = component.sourceReports[source];
          if (report.path !== expectedReport) {
            componentErrors.push(
              `source report mismatch: ${source} is present in ${report.path}, expected ${expectedReport ?? "no assigned report"}`,
            );
          }
          continue;
        }
        const excluded = exclusions.find(
          (item) =>
            measuredClass.source === resolveSource(item.path, root).value,
        );
        if (!excluded) {
          componentErrors.push(
            `unclassified report source: ${measuredClass.filename}`,
          );
        }
      }
    }

    const unmeasured = component.unmeasured ?? [];
    for (const source of unmeasured) {
      componentErrors.push(
        `unmeasured source: ${source.path} (${source.reason})`,
      );
    }

    const summary = summarize(
      componentCounts,
      lineThresholdPercent,
      branchThresholdPercent,
      enforceThresholds,
    );
    if (!summary.passed) {
      componentErrors.push(
        !enforceThresholds
          ? "component has no executable line measurements."
          : lineThresholdPercent === branchThresholdPercent
            ? `component requires >=${lineThresholdPercent}% line and branch coverage.`
            : `component requires >=${lineThresholdPercent}% line and >=${branchThresholdPercent}% branch coverage.`,
      );
    }
    errors.push(
      ...componentErrors.map((message) => `${component.id}: ${message}`),
    );
    for (const key of COUNT_KEYS) {
      aggregateCounts[key] += componentCounts[key];
    }
    components.push({
      id: component.id,
      ...summary,
      passed: summary.passed && componentErrors.length === 0,
      sources: measuredSources,
      validatedMetadata,
      validatedDeclarative,
      unmeasured,
      errors: componentErrors,
    });
  }

  const aggregate = summarize(
    aggregateCounts,
    lineThresholdPercent,
    branchThresholdPercent,
    enforceThresholds,
  );
  if (!aggregate.passed) {
    errors.push(
      !enforceThresholds
        ? "aggregate has no executable line measurements."
        : lineThresholdPercent === branchThresholdPercent
          ? `aggregate requires >=${lineThresholdPercent}% line and branch coverage.`
          : `aggregate requires >=${lineThresholdPercent}% line and >=${branchThresholdPercent}% branch coverage.`,
    );
  }
  return {
    thresholdPercent: lineThresholdPercent,
    lineThresholdPercent,
    branchThresholdPercent,
    passed: errors.length === 0,
    components,
    aggregate,
    errors,
  };
}

function xmlAttribute(value) {
  return value
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

export function formatNativeCobertura(sources) {
  const languages = new Map([
    [".cs", "csharp"],
    [".js", "javascript"],
    [".mjs", "javascript"],
    [".ts", "typescript"],
  ]);
  const groups = new Map();
  for (const [filename, measurements] of sources) {
    const language = languages.get(path.extname(filename));
    if (!language)
      throw new Error(`Unsupported coverage language: ${filename}`);

    const lines = new Map();
    for (const { number, covered } of measurements) {
      if (!Number.isSafeInteger(number) || number < 1) {
        throw new Error(`Invalid coverage line number: ${filename}`);
      }
      lines.set(number, lines.get(number) || covered);
    }
    if (!lines.size)
      throw new Error(`No covered or uncovered lines: ${filename}`);

    if (!groups.has(language)) {
      groups.set(language, { covered: 0, valid: 0, classes: [] });
    }
    const group = groups.get(language);
    const covered = [...lines.values()].filter(Boolean).length;
    group.covered += covered;
    group.valid += lines.size;
    const entries = [...lines]
      .sort(([a], [b]) => a - b)
      .map(
        ([number, hit]) => `<line number="${number}" hits="${hit ? 1 : 0}"/>`,
      )
      .join("");
    const name = xmlAttribute(filename);
    group.classes.push(
      `<class name="${name}" filename="${name}" line-rate="${covered / lines.size}" branch-rate="0" complexity="0"><methods/><lines>${entries}</lines></class>`,
    );
  }

  return new Map(
    [...groups].map(([language, { covered, valid, classes }]) => {
      const rate = covered / valid;
      return [
        language,
        `<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="${rate}" lines-covered="${covered}" lines-valid="${valid}" branch-rate="0" branches-covered="0" branches-valid="0" complexity="0" version="1.0" timestamp="0">
<sources/><packages><package name="${language}" line-rate="${rate}" branch-rate="0" complexity="0"><classes>
${classes.join("\n")}
</classes></package></packages></coverage>
`,
      ];
    }),
  );
}

export function formatReport(report) {
  const lines = ["Component | Lines | Branches | Result"];
  for (const component of report.components) {
    const line =
      component.linePercent === null
        ? "unmeasured"
        : `${component.linePercent.toFixed(2)}%`;
    const branch =
      component.branchPercent === null
        ? "unmeasured"
        : `${component.branchPercent.toFixed(2)}%`;
    lines.push(
      `${component.id} | ${line} (${component.linesCovered}/${component.linesValid}) | ${branch} (${component.branchesCovered}/${component.branchesValid}) | ${component.passed ? "PASS" : "FAIL"}`,
    );
    for (const metadata of component.validatedMetadata ?? []) {
      lines.push(
        `${component.id} | validated non-executable metadata: ${metadata.path} (${metadata.kind}; no coverage counts)`,
      );
    }
    for (const declarative of component.validatedDeclarative ?? []) {
      lines.push(
        `${component.id} | validated declarative source: ${declarative.path} (${declarative.kind}; no coverage counts)`,
      );
    }
  }
  const aggregate = report.aggregate;
  lines.push(
    `aggregate (measured sources only) | ${aggregate.linePercent === null ? "unmeasured" : `${aggregate.linePercent}%`} (${aggregate.linesCovered}/${aggregate.linesValid}) | ${aggregate.branchPercent === null ? "unmeasured" : `${aggregate.branchPercent}%`} (${aggregate.branchesCovered}/${aggregate.branchesValid}) | ${report.passed ? "PASS" : "FAIL"}`,
  );
  return {
    lines,
    errors: report.errors.map((error) => `::error::${error}`),
  };
}

function printReport(report) {
  const output = formatReport(report);
  for (const line of output.lines) console.log(line);
  for (const error of output.errors) console.error(error);
}

export async function loadValidatedSourceContents(
  inventory,
  rootPath = repositoryRoot,
) {
  const root = sourcePath(rootPath);
  const sourceContents = new Map();
  if (
    inventory.components.some(
      (component) => component.validatedMetadata?.length,
    )
  ) {
    sourceContents.set(
      MONITOR_METADATA_PATH,
      await readFile(path.resolve(rootPath, MONITOR_METADATA_PATH), "utf8"),
    );
  }
  for (const component of inventory.components) {
    for (const declarative of component.validatedDeclarative ?? []) {
      if (typeof declarative?.path === "string" && declarative.path.trim()) {
        resolveSource(declarative.path, root);
        try {
          sourceContents.set(
            declarative.path,
            await readFile(path.resolve(rootPath, declarative.path), "utf8"),
          );
        } catch (error) {
          if (error.code !== "ENOENT") throw error;
        }
      }
    }
  }
  return sourceContents;
}

async function main(args) {
  const nativeSources = args.at(-1) === "--native" ? new Map() : undefined;
  if (nativeSources) args = args.slice(0, -1);
  if (args.length < 1 || args.length > 2) {
    throw new Error(
      "Usage: node scripts/coverage/gate.mjs <reports-directory> [summary.json] [--native]",
    );
  }
  const reportsDirectory = path.resolve(args[0]);
  const inventory = JSON.parse(await readFile(inventoryPath, "utf8"));
  const reportPaths = [
    ...new Set(inventory.components.flatMap((component) => component.reports)),
  ];
  const reports = new Map();
  for (const reportPath of reportPaths) {
    const fullPath = path.resolve(reportsDirectory, reportPath);
    if (!fullPath.startsWith(`${reportsDirectory}${path.sep}`)) {
      throw new Error(`Report path escapes its directory: ${reportPath}`);
    }
    try {
      reports.set(reportPath, await readFile(fullPath, "utf8"));
    } catch (error) {
      if (error.code !== "ENOENT") throw error;
    }
  }

  const sourceContents = await loadValidatedSourceContents(
    inventory,
    repositoryRoot,
  );
  const report = evaluateCoverage(
    inventory,
    reports,
    repositoryRoot,
    sourceContents,
    nativeSources,
  );
  printReport(report);
  if (args[1]) {
    const outputPath = path.resolve(args[1]);
    await writeFile(outputPath, `${JSON.stringify(report, null, 2)}\n`);
  }
  if (!report.passed) {
    process.exitCode = 1;
  } else if (nativeSources) {
    const coverage = formatNativeCobertura(nativeSources);
    const directory = path.join(reportsDirectory, "native");
    await mkdir(directory, { recursive: true });
    for (const [language, xml] of coverage) {
      await writeFile(path.join(directory, `${language}.xml`), xml);
    }
  }
}

if (
  process.argv[1] &&
  path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(`::error::${error.message}`);
    process.exitCode = 1;
  });
}
