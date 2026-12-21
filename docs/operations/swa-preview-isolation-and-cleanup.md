# Azure Static Web Apps Preview Isolation and Cleanup

**Status:** Operational contract and remediation record for [#206](https://github.com/Jamula/Jamula-www-Website/issues/206) (related: [#183](https://github.com/Jamula/Jamula-www-Website/issues/183), [#180](https://github.com/Jamula/Jamula-www-Website/issues/180)).
**Authority boundary:** Preserves strict secretless PR builds and main-only `workflow_run` deployment isolation. No production deployment, paid tier upgrade, or weakened security control is authorized here.

## Root cause of automated `action: close` failure

1. **Pinned action contract:** `.github/workflows/azure-static-web-apps-preview.yml` invokes `Azure/static-web-apps-deploy@4d27395796ac319302594769cfe812bd207490b1`, whose Docker entrypoint executes `/bin/staticsites/StaticSitesClient $INPUT_ACTION`.
2. **Upload vs. close asymmetry under `workflow_run`:**
   - For `action: upload`, passing `deployment_environment: <pr-number>` with `production_branch: main` creates an isolated **named preview environment** on `swa-jamula-web-prod` (`westus2`) at `https://victorious-ocean-0d4abea1e-<pr-number>.westus2.3.azurestaticapps.net` (verified against `^https://victorious-ocean-0d4abea1e-${PR_NUMBER}(\.westus2)?\.3\.azurestaticapps\.net$`) without exposing `SWA_NET_DEPLOYMENT_TOKEN` to untrusted PR branches.
   - For `action: close`, Azure Static Web Apps `StaticSitesClient` expects a native `pull_request` workflow event (`GITHUB_EVENT_NAME=pull_request`) against a PR-tracked environment. Under `workflow_run`, even with `deployment_environment: 202` and a synthesized `.preview/event.json` copied to `$GITHUB_EVENT_PATH`, Azure's content server rejected run `46114271793` (2026-11-28) with:
     `BadRequest: Request is missing the pull request id`.
3. **Free-tier quota exhaustion symptom:** Because failed `close` runs left closed PR named preview environments behind, the Free-tier SWA (`ashy-beach-033c7d01e`, 3 staging-environment maximum) rejected run `46741964177` (2026-12-01, PR `#211`) with:
   `BadRequest: This Static Web App already has the maximum number of staging environments`.
4. **West US 2 regional preview hostname finding (run `47736222302`):** On `swa-jamula-web-prod` (`victorious-ocean-0d4abea1e` in `rg-jamula-web-prod`, `westus2`, subscription `7faa7eb7-9d9c-4629-bda5-06116254506b`), run `47736222302` (`2026-12-07T02:32:37Z`, PR `#211`, commit `ee58f193e751f8e2aa14566a84cd524a5b1eae47`, artifact `sha256:bef435db4fda135b4a61afe39146859154c0a9747764bc57d52922545ad41fd2`) succeeded in `Deploy selected PR preview` and emitted regional preview URL `https://victorious-ocean-0d4abea1e-211.westus2.3.azurestaticapps.net`, whereas the default production origin omits `.westus2` (`https://victorious-ocean-0d4abea1e.3.azurestaticapps.net`). Both `.github/workflows/azure-static-web-apps-preview.yml` and `.github/scripts/verify-preview.mjs` now strictly allow only numeric PR preview URLs matching `https://victorious-ocean-0d4abea1e-<pr-number>[.westus2].3.azurestaticapps.net` while continuing to reject production origins and foreign regions.

## Enforced workflow safeguards

Rather than weakening secret isolation by moving `SWA_NET_DEPLOYMENT_TOKEN` onto `pull_request` triggers or spoofing GitHub runner environment variables:

1. **Automatic `action: close` is blocked under `workflow_run`:** `.github/workflows/azure-static-web-apps-preview.yml` restricts `Azure/static-web-apps-deploy` strictly to `steps.current.outputs.deploy == 'true' && steps.gate.outputs.action == 'upload'` with `action: upload` hardcoded and a shell regex verifying `PREVIEW_ENVIRONMENT` matches `^[1-9][0-9]{0,15}$`.
2. **Zero fallback to production:** `previewEnvironment` (`.github/scripts/swa-preview.mjs`) rejects non-numeric names, `main`, closed PR uploads, fork head/base repos, stale head SHAs, and invalid PR numbers. `GovernanceValidator` verifies `workflow_run` isolation and `swa-deployment` environment scoping.
3. **Actionable cleanup reporting:** When `selectPreview` selects `close` (PR closed or deployable website changes removed) and `runPreviewRecheck` confirms PR identity has not drifted, `runPreviewRecheck` writes `Manual preview cleanup required` with the exact PR number, environment name, preview URL, and operator cleanup commands to `$GITHUB_STEP_SUMMARY` without invoking `Azure/static-web-apps-deploy` or touching production.
   The source workflow's PR-close runs conclude `skipped`, so the trusted preview workflow accepts skipped PR runs for reporting only ([#291](https://github.com/Jamula/Jamula-www-Website/issues/291)). When GitHub omits the PR association, the gate uses the run head commit to find the PR and still requires matching repository, target, branch and SHA. A skipped run whose PR has reopened or changed is ignored; only a successful source run can authorize an upload.

## Safe operator cleanup procedure

Because the Free SWA plan allows at most **3** active staging/preview environments, delete obsolete named preview environments after PRs merge or close:

### Option A: Azure CLI (owner-authorized operator session)

```bash
# 1. List active environments and confirm the target is a numeric PR preview (never "default")
az staticwebapp environment list \
  --name "<swa-net-app-name>" \
  --resource-group "<resource-group>" \
  --query "[].{name:name, status:status, hostname:hostname, prTitle:pullRequestTitle}" \
  --output table

# 2. Delete ONLY the obsolete numeric preview environment (e.g. 202)
az staticwebapp environment delete \
  --name "<swa-net-app-name>" \
  --resource-group "<resource-group>" \
  --environment-name "<pr-number>" \
  --yes

# 3. Confirm disappearance (HTTP 404 / removed from environment list) and confirm production apps unchanged
az staticwebapp environment list \
  --name "<swa-net-app-name>" \
  --resource-group "<resource-group>" \
  --query "[].{name:name, status:status, hostname:hostname}" \
  --output table
```

### Option B: Azure Portal

1. Open the `.net` Azure Static Web App resource (`swa-jamula-web-prod` / `victorious-ocean-0d4abea1e` in `rg-jamula-web-prod`, subscription `7faa7eb7-9d9c-4629-bda5-06116254506b`) in Azure Portal.
2. Navigate to **Settings -> Environments**.
3. Under **Staging**, select only obsolete numeric PR environments (never **Production / `default`**) and choose **Delete**.

## End-to-end disposable preview verification checklist

To complete live verification for `#206` after clearing stale staging slots:

- [ ] Clear obsolete closed PR staging environments using the operator cleanup procedure above.
- [ ] Open a disposable test PR touching `www/` (e.g., harmless comment or test artifact), verify `Azure Static Web Apps` builds `swa-site-<sha>` secretlessly, and verify `Azure Static Web Apps Preview` uploads to `https://victorious-ocean-0d4abea1e-<pr>.westus2.3.azurestaticapps.net`.
- [ ] Confirm live preview headers include `X-Robots-Tag: noindex, nofollow`, configured CSP, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, and `Permissions-Policy` via `verify-preview.mjs`.
- [ ] Close the disposable PR; confirm the preview workflow emits the `Manual preview cleanup required` summary without calling `action: close` or failing with `BadRequest`.
- [ ] Delete the disposable preview environment via Option A or B, verify the preview URL disappears, and confirm both production apps (`net` and `com`) remain untouched.
- [ ] Record the exact PR number, commit SHA, workflow run URLs, and observed output on `#206` and `#180`.
