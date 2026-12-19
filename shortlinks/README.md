# Jamula branded short links

This independent zero-dependency static component owns the URL redirects for
`s.jamula.net` and `s.jamula.com`. It is not part of the Azure-hosted
`www/` production artifact. The owner requested migration from the temporary
[Spellbook source](https://github.com/Jamula/Spellbook/tree/main/shortlinks)
to the website repository; track cutover under [#249](https://github.com/Jamula/Jamula-www-Website/issues/249).

| Path | HTTP status | Destination |
| --- | --- | --- |
| /spellbook | 302 | Existing Spellbook Pages app |
| /singapore | 302 | Existing invitation-only Singapore trip site |

The shared table intentionally creates both branded domain variants. The root
index retains only the existing Spellbook link; private-trip access is enforced
by the destination's sign-in and invitations, not by the redirect. Do not
place personal information, secrets, or signed URLs in the redirect table.
The legacy Bitly Spellbook aliases remain retired.

## Build and validation

From the repository root run:

```sh
node --test shortlinks/shortlinks.test.mjs
```

Cloudflare Pages project `jamula-links` uses a static output directory
`shortlinks/public`, no package install, and the existing simple build command
`echo Static short links ready`. A Git-connected Pages project may publish
commits to its configured production branch automatically, so pointing it at
this repository's `main` could bypass the owner-authorized manual production
release policy. This PR moves source and tests only; it does not authorize or
configure a production deployment. Keep the existing Spellbook production
source and domains unchanged until a separate reviewed change establishes and
tests an owner-authorized `workflow_dispatch` deployment from
`refs/heads/main` and confirms that Git pushes cannot publish to production.
No Azure deployment, new domain, paid product, or DNS change is needed for
this source migration.

## Cutover (not completed until verified)

1. Merge the exact reviewed source on protected main, with the required checks
   and owner approval. This merge alone does not authorize cutover. Before
   changing Cloudflare Pages, require a separate reviewed deployment change
   with an owner-authorized `workflow_dispatch` on `refs/heads/main`, and
   verify that production cannot be published by an ordinary Git push.
2. Record the existing Pages production deployment ID and source
   configuration for rollback. Configure the production project to publish
   only through the approved manual workflow while preserving the custom
   domains and other settings. If the existing project cannot meet that
   requirement, stop for an owner decision; do not connect it directly to this
   repository, trigger a production build, delete the live project, or alter
   DNS.
3. Use the approved manual workflow to deploy the reviewed `main` commit.
   Verify the production deployment and the initial redirect (do not follow)
   on `jamula-links.pages.dev`, `s.jamula.net`, and `s.jamula.com`, for both
   paths, expecting the exact destinations from `_redirects` and HTTP 302.
   Confirm that the invitation-only destination still requires authorization.
4. If verification fails, restore the prior production deployment/source;
   preserve existing DNS and custom domains. Once verified, retire the
   obsolete Spellbook redirect source and regression wiring via reviewed PR.
   Preserve original Spellbook app and its redirect destination.

No migration status is implied by this source change alone.
