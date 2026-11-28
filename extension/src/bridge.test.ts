import { describe, expect, it } from 'vitest';
import { cookiesReply, parseCookiesGet } from './bridge';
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
