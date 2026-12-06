import type { APIRoute } from "astro";
import { getCollection } from "astro:content";
import {
  loadApprovedPublicationManifest,
  renderLlmsTxt,
  selectApprovedCollectionNotes,
} from "../lib/publication-manifest.ts";

export const GET: APIRoute = async () => {
  const manifest = loadApprovedPublicationManifest();
  selectApprovedCollectionNotes(await getCollection("tech"), manifest);

  return new Response(renderLlmsTxt(manifest), {
    headers: {
      "Content-Type": "text/plain; charset=utf-8",
    },
  });
};
