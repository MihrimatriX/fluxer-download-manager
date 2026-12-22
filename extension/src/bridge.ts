// Cookie bridge, the pure part (no chrome.* calls here, so it runs under Vitest). background.ts keeps a
// native port open; through it Fluxer asks which cookies this browser would send with a link the user
// copied and pasted into the app, because such a link reaches Fluxer without the browser's session.
import { isHttp, toCookieDto } from './capture';
import { PROTOCOL_VERSION, type CookieDto, type CookiesResult } from './protocol';

/** Wakes the worker to reopen the port after the host or Fluxer went away. */
export const BRIDGE_ALARM = 'fluxer-bridge';

/** A well-formed cookies.get for one http(s) address, or undefined for anything else on the port. */
export function parseCookiesGet(msg: unknown): { id: string; url: string } | undefined {
  if (typeof msg !== 'object' || msg === null) return undefined;
  const m = msg as { protocolVersion?: unknown; id?: unknown; type?: unknown; payload?: { url?: unknown } | null };
  if (m.protocolVersion !== PROTOCOL_VERSION || m.type !== 'cookies.get' || typeof m.id !== 'string' || !m.id) return undefined;
  const url = m.payload?.url;
  return typeof url === 'string' && isHttp(url) ? { id: m.id, url } : undefined;
}

/** The answer: the request's id, and no cookies at all when the user turned sharing off. */
export function cookiesReply(id: string, userAgent: string, cookies: CookieDto[], share: boolean): CookiesResult {
  return { protocolVersion: PROTOCOL_VERSION, id, type: 'cookies.result', payload: { userAgent, cookies: share ? cookies : [] } };
}

export type CookieGetter = (details: chrome.cookies.GetAllDetails) => Promise<chrome.cookies.Cookie[]>;

/** Top-level origin ("https://site.example") for CHIPS partition keys, or undefined if not http(s). */
export function topLevelSiteOf(url: string | undefined): string | undefined {
  if (!isHttp(url)) return undefined;
  try { return new URL(url!).origin; } catch { return undefined; }
}

/**
 * Collects unpartitioned and CHIPS partitioned cookies for `urls`.
 * When `topLevelSite` is known (from the tab that triggered the download), cookies partitioned under
 * that site are merged in; without it (pasted links over the bridge), all partitions are checked as a
 * fallback without overwriting unpartitioned cookies.
 */
export async function collectCookies(
  getAll: CookieGetter,
  urls: (string | undefined)[],
  opts: { storeId?: string; topLevelSite?: string } = {},
): Promise<CookieDto[]> {
  const out = new Map<string, CookieDto>();
  const keyOf = (c: chrome.cookies.Cookie) => `${c.name}|${c.domain}|${c.path}`;
  const base = opts.storeId ? { storeId: opts.storeId } : {};

  for (const url of new Set(urls)) {
    if (!url || !isHttp(url)) continue;
    for (const c of await getAll({ ...base, url })) {
      out.set(keyOf(c), toCookieDto(c));
    }
    try {
      const partitionKey = opts.topLevelSite ? { topLevelSite: opts.topLevelSite } : {};
      for (const c of await getAll({ ...base, url, partitionKey })) {
        const key = keyOf(c);
        if (opts.topLevelSite || !out.has(key)) out.set(key, toCookieDto(c));
      }
    } catch {
      // Older Chromium (< 119) or runtimes without partitionKey support: keep unpartitioned cookies.
    }
  }
  return [...out.values()];
}
