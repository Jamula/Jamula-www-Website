import { defineConfig } from "astro/config";
import sitemap from "@astrojs/sitemap";
import { loadApprovedPublicationManifest } from "./src/lib/publication-manifest.ts";

const manifest = loadApprovedPublicationManifest();
const SITE_URL = manifest.baseline.canonicalUrl.replace(/\/$/, "");

export default defineConfig({
  site: SITE_URL,
  output: "static",
  integrations: [
    sitemap({
      // Exclude Azure Static Web Apps system paths and any /tech/ route absent from the approved manifest.
      filter: (page) =>
        !page.includes("/.auth/") &&
        !page.includes("/api/") &&
        (!page.includes("/tech/") || manifest.allowedUrls.has(page)),
    }),
  ],
  build: {
    // Inline small stylesheets to keep the HTTP waterfall shallow.
    inlineStylesheets: "auto",
  },
  vite: {
    build: {
      // Emit source maps for debugging without shipping raw source.
      sourcemap: false,
    },
  },
});
