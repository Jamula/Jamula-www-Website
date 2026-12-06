# Dual-Site Release Recovery and Source Recovery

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

**Forward-retry classification rule:** Forward retry re-dispatches the exact reviewed `main` SHA without reverting source code. Unpublished material targets (for example, inaugural `0.1.0` or an unpublished `0.1.1` when `0.1.0` is the prior published release) forward-retry with `change_type=material`. Only an existing published release target (`targetVersion === previousVersion`) reuses `change_type=fix`. **Source recovery** (reverting `main` via a reviewed PR and dispatching `change_type=fix`) is a separate path and is not a forward retry.

| Scenario | `net` | `com` | `publish` | Tag / Release | `planDualSiteRecovery` status and approved recovery action |
| --- | --- | --- | --- | --- | --- |
| Converged release | `success` | `success` | `success` | Fully published (`material`) or reused (`fix`) | `converged` (`none`): no recovery needed; record 4-host post-deploy evidence. |
| First-release partial drift (`v0.1.0` never published) | `success` | `failure` (or vice versa) | `skipped` | None created | `partial-drift`: keep `main` at the exact reviewed SHA; resolve the failed app's token, transient, or quota issue and forward-retry with `change_type=material`. `selectRelease` deterministically selects `0.1.0` again without skipping versions. |
| Post-baseline partial drift (last-known-good `vX.Y.Z` exists) | `success` | `failure` (or vice versa) | `skipped` | New tag not created | `partial-drift`:<br>**Forward retry:** if transient, re-dispatch the exact reviewed `main` SHA with `change_type=material` for an unpublished material target (for example, `0.1.1` after `0.1.0`) or `change_type=fix` only when retrying the existing published release target (`targetVersion === previousVersion`).<br>**Source recovery:** if the change itself is faulty, follow [Source recovery and exact-artifact rollback status](#source-recovery-and-exact-artifact-rollback-status) to revert on `main` via a reviewed PR and dispatch `change_type=fix` with owner authorization. |
| Both apps failed (first-release or post-baseline) | `failure` | `failure` | `skipped` | None created | `unverified-live-state` (`inspect-both-apps-before-recovery`): uploads may have replaced production content on one or both apps before `verifyProductionSite` failed—**never assume neither app changed**. Inspect both live apps (`/release.json`, headers, and served content) and failure logs before deciding between a forward retry (`change_type=material` for an unpublished target such as `0.1.0` or `0.1.1`; `change_type=fix` only when `targetVersion === previousVersion`) and source recovery via a reviewed revert PR on `main`. |
| Publish failed, tag/release state not yet inspected | `success` | `success` | `failure` | Unknown (`releaseState: "unknown"`) | `publish-state-unknown` (`inspect-tags-and-releases-before-recovery`): a failed `publish` job does not prove the tag or GitHub Release is absent (for example, `azure-static-web-apps.yml` can create the tag and release and then fail the final `main` check). Inspect `refs/tags` and GitHub Releases before selecting any recovery action. |
| Publish failed after GitHub Release was already created | `success` | `success` | `failure` | Published (`releaseState: "published"`) | `published-with-post-check-failure` (`inspect-published-release-no-material-retry`): `releasePublished` is `true`; **do not** run a `material` retry. Inspect the published release, confirm both live `/release.json` endpoints match the tagged SHA, and inspect the newer `main` commit that advanced during publication. |
| Publish interrupted before tag creation | `success` | `success` | `failure` / `skipped` | Confirmed absent (`releaseState: "absent"`) | `publish-interrupted`: after confirming both live `/release.json` endpoints and verifying no target tag or orphaned tag exists in `refs/tags` or GitHub Releases, forward-retry the exact reviewed `main` SHA (`change_type=material` for an unpublished target, or `change_type=fix` only when `targetVersion === previousVersion`) and verify convergence. |
| Publish interrupted with orphaned tag (`vX.Y.Z` tag created, GitHub Release missing) | `success` | `success` | `failure` | Orphaned tag only (`releaseState: "orphan-tag"`) | `orphan-tag-conflict` (`reconcile-orphan-tag-before-redispatch`): **do not** redispatch yet. `selectRelease` in `prepare` rejects any version tag without a published release with `Release tag without a published release` for both `material` and `fix`. Complete [Owner-authorized orphaned tag reconciliation](#owner-authorized-orphaned-tag-reconciliation) before any redispatch. |
| Live verification failure (`release.json`, CSP, `robots.txt`, or `404`) | `failure` | `success` or `failure` | `skipped` | None created | Treat every failed app as unhealthy (`production-<app>` marked `failure`) and assume uploads may have altered production content before verification failed. Inspect `verifyProductionSite` errors and both live apps (`partial-drift` if one app succeeded; `unverified-live-state` if both failed), then forward-retry or perform source recovery on `main` with owner authorization. |

### Owner-authorized orphaned tag reconciliation

An **orphaned tag** (a `vX.Y.Z` Git tag created before GitHub Release publication failed) is distinct from a **fully published release** (a `vX.Y.Z` tag paired with a published, non-draft, non-prerelease GitHub Release). In `.github/workflows/azure-static-web-apps.yml`, `selectRelease` (`.github/scripts/release.mjs`) runs during `prepare` and rejects any version tag without a published release with `Release tag without a published release` for both `change_type=material` and `change_type=fix`. Any immediate redispatch therefore fails in `prepare` before build, deployment, or publication.

When `planDualSiteRecovery` returns `status: "orphan-tag-conflict"` (`recoveryAction: "reconcile-orphan-tag-before-redispatch"`), operators must obtain separate owner authorization to reconcile the incomplete tag/release pair **before** redispatching:

1. Inspect `refs/tags` and published GitHub Releases to identify the exact orphaned `vX.Y.Z` tag and its commit SHA, and inspect `/release.json` on both `net` and `com`.
2. Choose one owner-authorized reconciliation path:
   - **Publish the missing GitHub Release (verified exact SHA live on both apps):** if both `net` and `com` are verified on the exact commit SHA referenced by the orphaned `vX.Y.Z` tag (matching `/release.json`, headers, `/robots.txt`, and `404`), obtain owner authorization to publish the GitHub Release for that exact tag. Once published, tag and release history match and no redispatch is required for that release.
   - **Delete the unverified orphaned tag (re-deploy required):** if either app is unverified or the release must be rebuilt/re-deployed, obtain owner authorization to delete the orphaned `vX.Y.Z` tag so tag history matches published GitHub Releases. Only after tag/release parity is restored, re-dispatch `azure-static-web-apps.yml` on the reviewed `main` SHA (`change_type=material` for the unpublished target version, or `change_type=fix` only when `targetVersion === previousVersion`).

### Source recovery and exact-artifact rollback status

`azure-static-web-apps.yml` intentionally has **no arbitrary revision override input** on `workflow_dispatch` (enforced by `.github/scripts/swa-preview.test.mjs` and `.github/scripts/release.test.mjs`). Every `workflow_dispatch` rebuilds `www/` from `refs/heads/main`, stamps `/release.json` with a new `revision`, `run`, and `attempt`, and emits a **new SLSA-attested artifact digest** (`sha256:...`).

Because redispatch rebuilds the site and stamps new release metadata, the procedure below is **source recovery with a new digest and attestation**—it cannot restore the last-known-good artifact digest byte-for-byte. **Exact-artifact rollback** (replaying a retained immutable artifact archive without rebuilding) **remains pending** until retained-artifact replay is implemented and rehearsed.

Source recovery always flows through protected `main` and is kept separate from forward retry:

1. Identify the last-known-good published GitHub Release tag (`vX.Y.Z`), its commit SHA, and its recorded SLSA-attested artifact digest (`sha256:...`) as the reference baseline.
2. Create a reviewed revert PR restoring `main` to the last-known-good `www/` source tree and merge after required CI passes.
3. Obtain owner authorization for the exact reverted `main` SHA and dispatch `gh workflow run azure-static-web-apps.yml --ref main -f change_type=fix` (reusing the latest published release version while producing a new commit revision, run, attempt, and SLSA-attested artifact digest).
4. Verify all four HTTPS hosts (`jamula.net`, `www.jamula.net`, `jamula.com`, `www.jamula.com`) return HTTP 200, `canonical` pointing to `https://jamula.net/`, matching `/release.json` for the new source-recovery run, configured CSP and security headers, `/robots.txt`, `/sitemap-index.xml`, and custom `404` (`Page not found — Jamula`), and record the new artifact digest and attestation.
5. Escalate to the account owner (Cyrus) if Azure platform, token, or DNS faults prevent convergence within the Phase 1 RTO target (4 hours).

## Offline zero-spend rehearsal evidence

Rehearsed offline without live Azure calls, secrets, or spend via `node --test .github/scripts/release.test.mjs`:

- Simulated first-app (`net`) failure, second-app (`com`) failure, both-apps failure, verification failure (`release.json`, CSP, `robots.txt`, `404`), interrupted publish, orphaned tag (`vX.Y.Z` tag without a published GitHub Release), stale `main`, and mutated release history.
- Verified `publish` never writes tags or GitHub Releases on partial success (`no-tag-on-partial-success`), and rehearsed post-release final-`main`-check failure where `publish` exits non-zero after tag and GitHub Release creation (`releaseState: "published"` -> `published-with-post-check-failure`, `releasePublished: true`, no `material` retry; `releaseState: "unknown"` -> `publish-state-unknown`, requiring tag/release inspection first).
- Verified orphan-tag fail-closed behavior: `planDualSiteRecovery` classifies an orphaned tag as `status: "orphan-tag-conflict"` with `recoveryAction: "reconcile-orphan-tag-before-redispatch"`, and `selectRelease` rejects any tag without a published release with `Release tag without a published release` for both `material` and `fix`.
- Verified both-apps-failed classification returns `status: "unverified-live-state"` with `recoveryAction: "inspect-both-apps-before-recovery"`, requiring operators to inspect both live apps rather than assuming uploads left production unchanged.
- Verified forward-retry classification: unpublished material targets (initial `0.1.0`, or an unpublished `0.1.1` when `0.1.0` is the prior published release) forward-retry as `change_type=material`, while only an existing published release target (`targetVersion === previousVersion`) reuses `change_type=fix`.
- **Pending items:** Exact-artifact rollback (retained-artifact replay without rebuilding) remains pending until implemented and rehearsed; live four-host post-release verification remains pending owner authorization and inaugural `v0.1.0` dispatch in `#180` / `#183`.
