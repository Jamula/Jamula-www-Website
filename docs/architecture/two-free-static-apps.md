# Two Free Azure Static Web Apps

Cyrus approved two Free apps in Azure subscription `Jamula-Website`
(`7faa7eb7-9d9c-4629-bda5-06116254506b`, resource group `rg-jamula-web-prod`,
`westus2`) to serve all four hostnames directly, without cross-host redirects.
This is the approved configuration; verify live DNS, TLS, and response behavior
independently before claiming operational success.

Active dual-site recovery planning (`planDualSiteRecovery`, `#205`) and Free-tier preview cleanup (`#206`) are documented in [dual-site release recovery](../operations/dual-site-release-recovery.md) and [SWA preview isolation and cleanup](../operations/swa-preview-isolation-and-cleanup.md); see [current architecture and trust boundaries](current-architecture.md) and the [current delivery roadmap](../roadmap/current-roadmap.md) for overall release sequencing and human gates.

| App                 | Hostnames                  | Azure hostname                                   |
| ------------------- | -------------------------- | ------------------------------------------------ |
| swa-jamula-web-prod | jamula.net, www.jamula.net | victorious-ocean-0d4abea1e.3.azurestaticapps.net |
| swa-jamula-com-prod | jamula.com, www.jamula.com | icy-ocean-051fbab1e.5.azurestaticapps.net        |

```mermaid
flowchart TB
  subgraph PR["Isolated Pull-Request Preview Flow"]
    PRB["PR Build (azure-static-web-apps.yml)<br/>No secrets · Emits swa-site-<sha>"]
    WFR["Trusted workflow_run (azure-static-web-apps-preview.yml)<br/>SHA-256 + .NET 11 JamulaValidation ZIP/CRC32/Config Check"]
    PRE["Numbered SWA Preview (<number>.3.azurestaticapps.net)<br/>Live headers, noindex & 404 verified · Never promoted"]
    PRB --> WFR --> PRE
  end

  subgraph REL["Authorized Production Release Flow (main only)"]
    DIS["Manual workflow_dispatch on main<br/>(change_type: material | fix)"]
    ART["Immutable Artifact + /release.json"]
    NET["swa-jamula-web-prod<br/>jamula.net · www.jamula.net"]
    COM["swa-jamula-com-prod<br/>jamula.com · www.jamula.com"]
    PUB["Verify Live CSP + /release.json on Both Apps<br/>→ Create Immutable Tag & GitHub Release"]
    DIS --> ART --> NET & COM --> PUB
  end
```

The production workflow builds one artifact and deploys it to both apps. Pull request previews remain on the original .net app only. Deployment jobs use the `swa-deployment` GitHub environment, restricted to the `main` branch. The .net token is environment secret `SWA_NET_DEPLOYMENT_TOKEN`; the .com token is `SWA_COM_DEPLOYMENT_TOKEN`. Never commit their values.

PR builds in `azure-static-web-apps.yml` do not deploy or consume deployment secrets, including for Dependabot. Production jobs require a `workflow_dispatch` event on `refs/heads/main`, latest-main SHA checks, and the main-only deployment environment; pushes do not deploy; a PR cannot unlock that environment by editing a job condition. `azure-static-web-apps-preview.yml` runs from the default branch after a successful build and uses the same restricted environment. It resolves the current same-repository PR, checks the workflow identity and head SHA, verifies the artifact's GitHub SHA-256 digest, rejects unsafe archive entries, and requires `staticwebapp.config.json` to match the trusted default branch. It never installs dependencies or executes PR scripts. The current PR is rechecked immediately before deployment; a validated positive numeric PR number is passed as the explicit `deployment_environment` input to the pinned Azure action for both upload and close. The returned URL must match that exact numbered environment before live verification. Closed PRs and PRs with no remaining deployable changes select cleanup through this same trusted workflow.

### Preview routing guardrail

The previous preview workflow attempted to override `GITHUB_EVENT_NAME`,
`GITHUB_REF`, and related variables with a synthesized PR event. The GitHub
runner's Docker handler writes runtime GitHub context over step environment
values before launching the container. The action therefore received
`workflow_run` on `main`, explaining why it returned the production URL despite
the generated PR event file. This is a routing failure, not transient readiness,
and must not be retried.

Preview deployment now uses the supported named-environment contract: the
environment name is exactly the validated PR number, preserving the numbered
hostname. The preview action is pinned to
`4d27395796ac319302594769cfe812bd207490b1`, whose manifest declares
`deployment_environment`, unlike the old `v1` tag commit. Production action pins
and production release gates are unchanged. This explicitly selects a numbered
named preview rather than relying on automatic PR-event inference. Both upload
and cleanup receive the same environment; reject invalid metadata before
artifact download and revalidate it before exposing the deployment token.
No fallback to production, empty environment, or broad workflow retry is allowed.

Official sources verified on 2026-11-08:
[runner Docker context handling](https://github.com/actions/runner/blob/main/src/Runner.Worker/Handlers/ContainerActionHandler.cs),
[pinned Azure action inputs](https://github.com/Azure/static-web-apps-deploy/blob/4d27395796ac319302594769cfe812bd207490b1/action.yml),
and [Azure named preview environments](https://learn.microsoft.com/azure/static-web-apps/named-environments).
Named-environment upload/close behavior, including cleanup of existing
PR-inferred environments, still needs an authorized exact-revision live run.
Offline tests establish selection and request contracts, not Azure operations.

## Release operations

Only an authorized operator should dispatch the workflow on current `main`:

```sh
gh workflow run azure-static-web-apps.yml --ref main --repo Jamula/Jamula-www-Website -f change_type=material
# For a fix-only deployment, use -f change_type=fix instead.
```

Choose **material** for a material production change: the first release is
`v0.1.0`, and subsequent material releases increment the patch component of the
highest published stable `vMAJOR.MINOR.PATCH` tag. Choose **fix** for bug or
script fixes only: the latest release and its immutable tag are reused, never
moved or rewritten. Fix-only deployment without a release fails explicitly;
use the material path to establish the first baseline. This is an operator
classification, not an inference from changed filenames. Published GitHub releases and matching tags are the durable release
history. `www/package.json` and its lockfile stay at the development baseline,
not the latest release version; no bot pushes to protected main. Malformed,
orphaned, draft, prerelease, duplicate, or pre-baseline version history fails
closed and requires investigation. Non-version tags are ignored. A material
release of the same SHA as the latest release is rejected.

The event SHA must still be current main at selection, before each deployment,
and before publication. One build of that SHA produces an immutable artifact,
including `release.json` with version, revision, run ID and build attempt.
The selected release version is also displayed in the site footer and included
in consented Google Analytics events; pull-request previews omit it.
Before each Azure upload, the workflow creates a GitHub deployment record for
that app with the actual deployed SHA, selected release tag and release URL,
classification, run and build attempt in its payload. The record reports
in-progress, then success only after that app's verification, or failure if
the upload or verification fails. The release tag identifies the material
release commit; for fixes the separately recorded and stamped deployed SHA may
be newer. A material deployment's release URL may not exist until publication.
Both apps deploy that artifact and verify this identity and the existing live
security/configuration checks. Publication rechecks both live identities and
the complete selected release history, atomically creates the material tag at
the selected SHA, then creates the GitHub Release only after both deployment
jobs succeed; fixes create neither tag nor release. Runs share the production
concurrency group; GitHub may replace a pending run, so check the specific run
status rather than treating dispatch as success. Non-main dispatches fail.

The repository must allow the workflow's `GITHUB_TOKEN` contents-write
permission to create tags and releases (limited to the publication job), and
deployments-write permission for each production deployment job. Configure tag rules to reserve release tags for the authorized
release process without blocking that token, and maintain the existing branch
and environment protections. Verify actual settings and secrets; this document
is not evidence that they are configured. Other release writers and Azure
operators must be coordinated with this pipeline: its concurrency group cannot
serialize external changes. Main checks are point-in-time, not a transaction
locking the branch; avoid merging during release and inspect the run if main
moves. A move during publication can leave a published release with a failed
run; inspect the tag, release and live metadata before any recovery.

Azure deployments to the two apps are not atomic. A failure may leave one app
updated and the other unchanged, even though no new release is published. A
successful app record does not imply the other app or publication succeeded.
Check the GitHub deployment records and their statuses, both jobs, both live
`/release.json` files and all four hostnames. A canceled run, status API failure,
or interruption may leave an in-progress record; an API failure can also
leave an uncertain record even when the response was lost. Investigate against
the run and live identities rather than assuming a rollback. Fix the
cause and rerun failed jobs only while the original SHA is still current and
history is unchanged; publication rechecks both identities and the selected
history fingerprint. A changed history or moved tag fails closed even when the
same version is still latest; investigate external writers before a fresh
dispatch. Alternatively, dispatch on current main after reviewing the partial
state and choosing the appropriate classification. If
publication created a tag but failed to create the GitHub Release, history
intentionally blocks retries: an authorized maintainer must investigate the tag,
its SHA, deployments and any release first, and reconcile the orphaned tag
under repository protections before retrying. Never infer success from a dispatch
or a single HTTP 200; inspect both deployments and the published release. A
failed release does not automatically roll back either app.

Cyrus selected this existing-app boundary for issue #32: no new preview app.
`SWA_NET_DEPLOYMENT_TOKEN` remains app-scoped, not preview-only. The protection
is the main-only GitHub environment, default-branch workflow, and
static-artifact boundary, not a narrower Azure token. A separate preview app is
required if preview-only credentials become mandatory. Missing secrets fail
explicitly rather than turning deployment failures into passing checks.
Configuration changes need to reach the default branch before they can be
previewed. Issue #32 is now closed; that closure does not independently prove
the current GitHub secret configuration or successful end-to-end live preview
and cleanup behavior.

**Required secret configuration:** `swa-deployment` must allow only `main`.
The .net and .com tokens belong in environment secrets
`SWA_NET_DEPLOYMENT_TOKEN` and `SWA_COM_DEPLOYMENT_TOKEN`. Remove any
repository-level copies of
`AZURE_STATIC_WEB_APPS_API_TOKEN_SWA_JAMULA_WEB_PROD` and
`AZURE_STATIC_WEB_APPS_API_TOKEN_SWA_JAMULA_COM_PROD`; repository-level copies
can be available to same-repository PR workflows even when the YAML does not
reference them. Use only environment secrets, never repository copies of the
new names. A workflow condition alone is not a credential boundary. This
document records the required configuration, not the current secret state;
verify repository settings before asserting migration completion.

Validate the boundary with `node --test .github/scripts/swa-preview.test.mjs`
and `dotnet run --project scripts/validation.tests/JamulaValidation.Tests.csproj --configuration Release`.

Node.js live preview verification retries only timeouts, temporary DNS failures,
connection resets/refusals, and HTTP 429/500/502/503/504 responses. Each of the
home, robots, and missing-route probes allows six attempts with delays of
2, 4, 8, 16, and 30 seconds (60 seconds of total backoff per probe); each request
uses a 20-second deadline covering connection and response reading. Authentication failures, redirects, permanent
DNS/TLS failures, unexpected statuses, and deterministic content/header failures
fail immediately. The missing-route probe accepts only the expected 404 body.
Retries are read-only verification requests, never deployment uploads or workflow
reruns. The exact selected-PR URL check still runs before any network verification;
a production URL or wrong PR identity must never be treated as a readiness issue.
Run `node --test .github/scripts/verify-preview.test.mjs` for the
focused retry checks, and `node --test .github/scripts/release.test.mjs` for
release selection and consolidated `production-deployment.mjs verify` checks across
the `.net` and `.com` apps.

These tests do not establish live deployment or cleanup behavior. For that,
inspect successful Actions runs for the exact default-branch workflow revision
and verify the numbered preview URL, noindex/security headers, artifact digest,
and cleanup. This configuration does not promote a preview, alter DNS, or
authorize a merge.

Leave the Azure default-domain redirect unset on both apps. HTTP should redirect to HTTPS on the same hostname. Azure provisions and renews certificates after custom-domain validation. Keep existing jamula.net canonical HTML tags for search indexing; these do not redirect visitors.

Microsoft 365 remains the authoritative DNS host. Preserve nameservers, MX,
SPF, DKIM, autodiscover, and other mail/service records. Add only Azure
ownership TXT and web A/CNAME records. Retrieve the current `.com` app's
`stableInboundIP` property from the exact Azure resource before changing any
apex A record; do not copy an old value from planning documents. Use the
generated hostname for the www CNAME. An apex A record serves a single Azure
region rather than providing alias-based global distribution.

Verify all four HTTPS URLs return 200 without cross-host redirects, valid TLS certificates, and matching site content. Verify each HTTP URL redirects to the same hostname over HTTPS. Recheck MX/SPF/DKIM after DNS changes.

Recovery requires an explicitly authorized release of a corrective change on main to both apps; there is no automated rollback or preview promotion. Do not remove apps, change DNS, or restore deployment tokens as repository secrets as part of routine release recovery.
