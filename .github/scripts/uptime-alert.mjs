const title = "Scheduled hostname monitor failure";
const marker = "<!-- jamula-uptime-monitor-alert -->";

export async function resolveOperationalMilestone(
  github,
  repo,
  prefix = "M01",
) {
  if (
    typeof github?.paginate !== "function" ||
    typeof github?.rest?.issues?.listMilestones !== "function"
  ) {
    return undefined;
  }
  try {
    const milestones = await github.paginate(
      github.rest.issues.listMilestones,
      {
        ...repo,
        state: "open",
        per_page: 100,
      },
    );
    const matching = milestones
      .filter(
        (item) =>
          Number.isSafeInteger(item?.number) &&
          item.number > 0 &&
          typeof item?.title === "string" &&
          (item.title === prefix ||
            item.title.startsWith(`${prefix} `) ||
            item.title.startsWith(`${prefix}-`)),
      )
      .sort((a, b) => a.number - b.number);
    return matching[0]?.number;
  } catch {
    return undefined;
  }
}

export async function escalate(github, repo, runUrl, options = {}) {
  const issues = await github.paginate(github.rest.issues.listForRepo, {
    ...repo,
    state: "open",
    per_page: 100,
  });
  const existing = issues.find(
    (issue) =>
      !issue.pull_request &&
      issue.title === title &&
      issue.user?.login === "github-actions[bot]" &&
      issue.body?.includes(marker),
  );
  if (existing) return existing;

  let milestone;
  if (Number.isSafeInteger(options.milestone) && options.milestone > 0) {
    milestone = options.milestone;
  } else if (options.milestone !== null) {
    milestone = await resolveOperationalMilestone(
      github,
      repo,
      options.milestonePrefix ?? "M01",
    );
  }

  const payload = {
    ...repo,
    title,
    body: `${marker}
The scheduled hostname monitor failed: ${runUrl}

Inspect the run logs and investigate DNS, HTTPS, site content, and monitor setup failures as applicable. See #183 for the launch and production-release gates. Do not deploy without separate authorization.

After remediation, run the monitor again and close this issue only when the failure is resolved. Further scheduled failures will reuse this open alert; closing it while failures persist allows a new alert to be created.`,
  };
  if (milestone !== undefined) {
    payload.milestone = milestone;
  }

  const { data } = await github.rest.issues.create(payload);
  return data;
}
