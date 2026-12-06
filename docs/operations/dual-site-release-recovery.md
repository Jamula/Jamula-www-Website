# Dual-Site Release Recovery and Exact-Artifact Rollback

**Status:** Operational runbook and offline rehearsal record for [#205](https://github.com/Jamula/Jamula-www-Website/issues/205) (related: [#183](https://github.com/Jamula/Jamula-www-Website/issues/183), [#180](https://github.com/Jamula/Jamula-www-Website/issues/180), [#204](https://github.com/Jamula/Jamula-www-Website/issues/204)).
**Authority boundary:** No production deployment, secret exposure, new Azure resource, or paid tier upgrade is authorized by this document. Production deployments run only via owner-authorized manual `workflow_dispatch` on `refs/heads/main`.

## Dual-site topology and failure domain

Jamula deploys one immutable, SLSA-attested static artifact (`swa-site-<40-char-sha>`) to two independent Free Azure Static Web Apps:

| App key | Environment secret | Default SWA origin | Approved custom hostnames |
| --- | --- | --- | --- |
| `net` | `swa-deployment/SWA_NET_DEPLOYMENT_TOKEN` | `https://ashy-beach-033c7d01e.7.azurestaticapps.net` | `https://jamula.net`, `https://www.jamula.net` |
| `com` | `swa-deployment/SWA_COM_DEPLOYMENT_TOKEN` | `https://red-cliff-0ee064a1e.2.azurestaticapps.net` | `https://jamula.com`, `https://www.jamula.com` |

Because `deploy` (`net`) and `deploy-com` (`com`) upload independently to two Azure Static Web Apps, partial failure can leave the four hostnames on different versions. `.github/workflows/azure-static-web-apps.yml` enforces these invariants:

1. Both `deploy` and `deploy-com` require `prepare`, `build`, and `attest` and run only on `workflow_dispatch` against `refs/heads/main`.
2. Each app records a GitHub Deployment (`production-net` / `production-com`) before upload, verifies live `/release.json`, CSP/security headers, `/robots.txt`, and custom `404` via `.github/scripts/production-deployment.mjs verify`, and records `success` or `failure` via `finish`.
3. `publish` (`needs: [prepare, build, deploy, deploy-com]`) never creates a Git tag or GitHub Release unless **both** apps succeed and both live `/release.json` documents match the exact `version`, `revision`, `run`, and `attempt`.

## Owner-authorized preflight evidence checklist (Checkpoint A)

Before authorizing the inaugural `v0.1.0` launch (`#180` Checkpoint A), the account owner records redacted, read-only verification for both Azure Static Web Apps:

- [ ] `swa-deployment` GitHub environment contains distinct, non-empty `SWA_NET_DEPLOYMENT_TOKEN` and `SWA_COM_DEPLOYMENT_TOKEN` scoped to `main` protection rules.
- [ ] `net` app SKU is `Free`, custom domains `jamula.net` and `www.jamula.net` are `Ready` with valid managed TLS certificates.
- [ ] `com` app SKU is `Free`, custom domains `jamula.com` and `www.jamula.com` are `Ready` with valid managed TLS certificates.
- [ ] Zero paid add-ons or plan upgrades configured on either resource.

## Dual-site failure matrix and recovery procedures

Recovery classification is implemented and unit-tested in `planDualSiteRecovery` (`.github/scripts/production-deployment.mjs`).

| Scenario | `net` | `com` | `publish` | Tag / Release | Approved recovery action |
| --- | --- | --- | --- | --- | --- |
| Converged release | `success` | `success` | `success` | Published (`material`) or reused (`fix`) | None; record 4-host post-deploy evidence. |
| First-release partial drift (`v0.1.0` never published) | `success` | `failure` (or vice versa) | `skipped` | None created | Keep `main` at the exact reviewed SHA; resolve the failed app's token/transient/quota issue and re-dispatch `change_type=material`. `selectRelease` deterministically selects `0.1.0` again without skipping versions. |
| First-release total failure | `failure` | `failure` | `skipped` | None created | Fix preflight/config defect on `main` via reviewed PR; re-dispatch `change_type=material` (`0.1.0`). |
| Post-baseline partial drift (last-known-good `vX.Y.Z` exists) | `success` | `failure` (or vice versa) | `skipped` | New tag not created | **Forward recovery:** if transient, re-dispatch `change_type=fix` (or `material` for an unpublished target) on the reviewed SHA so both apps converge.<br>**Rollback:** revert the offending commit on `main` via reviewed PR (restoring the last-known-good source tree) and dispatch `change_type=fix` with owner authorization; verify both apps serve the recovered artifact digest and matching `/release.json`. |
| Publish interrupted after both apps succeeded | `success` | `success` | `failure` / `skipped` | Missing or incomplete | Confirm both live `/release.json` endpoints and `refs/tags` / GitHub Releases state; re-dispatch exact `main` SHA (`material` if tag absent, `fix` if tag already exists) and verify convergence. |
| Live verification failure (`release.json`, CSP, `robots.txt`, or `404`) | `failure` | `success` or `failure` | `skipped` | None created | Treat the failed app as unhealthy (`production-<app>` marked `failure`). Inspect `verifyProductionSite` error, fix or revert on `main`, and re-dispatch with owner authorization. |

### Exact-artifact rollback constraints

`azure-static-web-apps.yml` intentionally has **no arbitrary revision override input** on `workflow_dispatch` (enforced by `.github/scripts/swa-preview.test.mjs` and `.github/scripts/release.test.mjs`). Rollback therefore always flows through protected `main`:

1. Identify the last-known-good GitHub Release tag (`vX.Y.Z`), its commit SHA, and its SLSA-attested artifact digest (`sha256:...`).
2. Create a reviewed revert PR restoring `main` to the last-known-good `www/` state and merge after required CI passes.
3. Obtain owner authorization for the exact reverted `main` SHA and dispatch `gh workflow run azure-static-web-apps.yml --ref main -f change_type=fix`.
4. Verify all four HTTPS hosts (`jamula.net`, `www.jamula.net`, `jamula.com`, `www.jamula.com`) return HTTP 200, `canonical` pointing to `https://jamula.net/`, matching `/release.json`, configured CSP and security headers, `/robots.txt`, `/sitemap-index.xml`, and custom `404` (`Page not found — Jamula`).
5. Escalate to the account owner (Cyrus) if Azure platform/token/DNS faults prevent convergence within the Phase 1 RTO target (4 hours).

## Offline zero-spend rehearsal evidence

Rehearsed offline without live Azure calls, secrets, or spend via `node --test .github/scripts/release.test.mjs`:

- Simulated first-app (`net`) failure, second-app (`com`) failure, verification failure (`release.json`, CSP, `robots.txt`, `404`), interrupted publish, stale `main`, and mutated release history.
- Verified `publish` never writes tags or GitHub Releases on partial success (`no-tag-on-partial-success`).
- Verified first-release idempotent retry re-selects `0.1.0` when no prior tag exists, and post-baseline `fix` reuses the latest published version.
- Live four-host post-release verification remains pending owner authorization and inaugural `v0.1.0` dispatch in `#180` / `#183`.
