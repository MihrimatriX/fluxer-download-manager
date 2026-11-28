// Cookie bridge, the pure part (no chrome.* calls here, so it runs under Vitest). background.ts keeps a
// native port open; through it Fluxer asks which cookies this browser would send with a link the user
// copied and pasted into the app, because such a link reaches Fluxer without the browser's session.
import { isHttp } from './capture';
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
