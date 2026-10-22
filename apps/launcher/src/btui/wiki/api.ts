import { httpGet } from "../../http/http";

export interface WikiLink {
  id: string;
  title: string;
  slug?: string;
}
export interface WikiResult extends WikiLink {
  snippet: string;
  titleMatch: boolean;
}
export interface WikiSearch {
  results: WikiResult[];
  trending: (WikiLink & { views: number })[];
  indexing: boolean;
  loaded: number;
  total: number;
  error?: string;
}
export type RichText = [string, [string, string?][]?][];
export interface WikiBlock {
  type: string;
  properties?: Record<string, RichText>;
  content?: string[];
  format?: { display_source?: string; table_block_column_order?: string[] };
}
export interface WikiArticle extends WikiLink {
  blocks: Record<string, WikiBlock>;
  links: WikiLink[];
}
export async function searchWiki(
  query: string,
  signal?: AbortSignal,
): Promise<WikiSearch> {
  const data = await httpGet(`/wiki?q=${encodeURIComponent(query)}`, {
    signal,
  });
  if (!Array.isArray(data?.results) || !Array.isArray(data?.trending))
    throw new Error("Wiki unavailable. Please reconnect and try again.");
  return data;
}
export async function readWiki(
  id: string,
  signal?: AbortSignal,
): Promise<WikiArticle> {
  const data = await httpGet(`/wiki?page=${encodeURIComponent(id)}`, {
    signal,
  });
  if (!data?.id || !data?.blocks || !Array.isArray(data?.links))
    throw new Error("Wiki page unavailable.");
  return data;
}
export const normalizeId = (id: string) => id.replace(/-/g, "").toLowerCase();

export function safeUrl(value?: string): string | undefined {
  if (!value) return;
  try {
    const url = new URL(value, "https://blackthorn-daoc.com");
    if (url.protocol === "https:" || url.protocol === "http:") return url.href;
  } catch {
    /* malformed source link */
  }
}

export function wikiLinkTarget(
  value: string,
  links: WikiLink[],
): string | undefined {
  const url = safeUrl(value);
  if (!url) return;
  const parsed = new URL(url);
  const last = parsed.pathname.split("/").filter(Boolean).pop() ?? "";
  const id = normalizeId(last.match(/[a-f0-9-]{32,36}$/i)?.[0] ?? "");
  const website =
    parsed.hostname === "blackthorn-daoc.com" &&
    parsed.pathname.startsWith("/wiki/");
  const notion =
    parsed.hostname === "notion.so" ||
    parsed.hostname.endsWith(".notion.so") ||
    parsed.hostname.endsWith(".notion.site");
  if (!website && !notion) return;
  return links.find(
    (link) =>
      (id && link.id === id) ||
      (website && link.slug === decodeURIComponent(last)),
  )?.id;
}
