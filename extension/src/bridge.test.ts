import { describe, expect, it, vi } from 'vitest';
import { collectCookies, cookiesReply, parseCookiesGet, topLevelSiteOf, type CookieGetter } from './bridge';
import { PROTOCOL_VERSION } from './protocol';

const ask = (payload: unknown, extra: Record<string, unknown> = {}) =>
  ({ protocolVersion: PROTOCOL_VERSION, id: 'abc', type: 'cookies.get', payload, ...extra });

describe('parseCookiesGet', () => {
  it('accepts a request for an http(s) link', () => {
    expect(parseCookiesGet(ask({ url: 'https://files.example/download.php?id=7' })))
      .toEqual({ id: 'abc', url: 'https://files.example/download.php?id=7' });
  });

  it('ignores other schemes, other types, other protocol versions and junk', () => {
    expect(parseCookiesGet(ask({ url: 'file:///C:/secret' }))).toBeUndefined();
    expect(parseCookiesGet(ask({ url: 'chrome://settings' }))).toBeUndefined();
    expect(parseCookiesGet(ask({ url: 'https://x' }, { type: 'status.get' }))).toBeUndefined();
    expect(parseCookiesGet(ask({ url: 'https://x' }, { protocolVersion: 99 }))).toBeUndefined();
    expect(parseCookiesGet(ask({ url: 'https://x' }, { id: '' }))).toBeUndefined();
    expect(parseCookiesGet(ask(null))).toBeUndefined();
    expect(parseCookiesGet('cookies.get')).toBeUndefined();
    expect(parseCookiesGet(null)).toBeUndefined();
  });
});

describe('cookiesReply', () => {
  const cookie = { name: 'sid', value: '1', domain: 'files.example', path: '/', secure: true, httpOnly: true };

  it('answers with the same id, the browser and its cookies', () => {
    expect(cookiesReply('abc', 'UA', [cookie], true)).toEqual({
      protocolVersion: PROTOCOL_VERSION, id: 'abc', type: 'cookies.result', payload: { userAgent: 'UA', cookies: [cookie] },
    });
  });

  it('sends no cookies when sharing is off, so Fluxer stops waiting at once', () => {
    expect(cookiesReply('abc', 'UA', [cookie], false).payload.cookies).toEqual([]);
  });
});

describe('topLevelSiteOf', () => {
  it('extracts http(s) origins and rejects non-http URLs', () => {
    expect(topLevelSiteOf('https://site.example/dl/page?x=1')).toBe('https://site.example');
    expect(topLevelSiteOf('http://localhost:8080/a')).toBe('http://localhost:8080');
    expect(topLevelSiteOf('chrome://extensions')).toBeUndefined();
    expect(topLevelSiteOf(undefined)).toBeUndefined();
  });
});

describe('collectCookies (CHIPS partitioned + unpartitioned)', () => {
  const mk = (name: string, value: string, domain = 'cdn.example', path = '/'): chrome.cookies.Cookie => ({
    name, value, domain, path, secure: true, httpOnly: true, hostOnly: true, session: true, storeId: '0', sameSite: 'no_restriction',
  });

  it('merges partitioned cookies for the active tab topLevelSite', async () => {
    const getAll = vi.fn<CookieGetter>(async (d) => {
      if (d.partitionKey?.topLevelSite === 'https://site.example') return [mk('chips', 'p1'), mk('sid', 'from-tab')];
      return [mk('sid', 'unpart')];
    });

    const out = await collectCookies(getAll, ['https://cdn.example/f.zip', 'https://cdn.example/f.zip', 'chrome://x'], {
      storeId: '1', topLevelSite: 'https://site.example',
    });

    expect(getAll).toHaveBeenCalledTimes(2);
    expect(getAll).toHaveBeenNthCalledWith(1, { storeId: '1', url: 'https://cdn.example/f.zip' });
    expect(getAll).toHaveBeenNthCalledWith(2, { storeId: '1', url: 'https://cdn.example/f.zip', partitionKey: { topLevelSite: 'https://site.example' } });
    expect(out.map((c) => `${c.name}=${c.value}`)).toEqual(['sid=from-tab', 'chips=p1']);
  });

  it('falls back to all partitions without topLevelSite while keeping unpartitioned precedence', async () => {
    const getAll = vi.fn<CookieGetter>(async (d) => {
      if (d.partitionKey) return [mk('sid', 'other-site'), mk('chips', 'only-part')];
      return [mk('sid', 'main')];
    });

    const out = await collectCookies(getAll, ['https://cdn.example/f.zip']);

    expect(getAll).toHaveBeenNthCalledWith(2, { url: 'https://cdn.example/f.zip', partitionKey: {} });
    expect(out.map((c) => `${c.name}=${c.value}`)).toEqual(['sid=main', 'chips=only-part']);
  });

  it('keeps unpartitioned cookies when the browser rejects partitionKey', async () => {
    const getAll = vi.fn<CookieGetter>(async (d) => {
      if (d.partitionKey) throw new Error('Unexpected property: partitionKey');
      return [mk('sid', '1')];
    });

    const out = await collectCookies(getAll, ['https://cdn.example/f.zip'], { topLevelSite: 'https://site.example' });
    expect(out.map((c) => `${c.name}=${c.value}`)).toEqual(['sid=1']);
  });
});
