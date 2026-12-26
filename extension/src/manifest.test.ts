/// <reference types="vite/client" />
import { describe, expect, it } from 'vitest';
import { FIREFOX_ID, FIREFOX_MIN_VERSION, firefoxManifest, storeManifest, storeMessages } from '../scripts/manifest.mjs';

type Manifest = Record<string, any>;
const raw = import.meta.glob<string>(['../public/manifest.json', '../../src/Fluxer.Ipc/Protocol.cs'], { eager: true, query: '?raw', import: 'default' });
const manifest: Manifest = JSON.parse(raw['../public/manifest.json']);

describe('storeManifest', () => {
  it('drops the dev key and keeps everything else', () => {
    const m = storeManifest(manifest);
    expect(m.key).toBeUndefined();
    expect(m.background).toEqual(manifest.background);
    expect(m.permissions).toEqual(manifest.permissions);
  });
});

describe('storeMessages', () => {
  const locales = import.meta.glob<Record<string, { message: string }>>('../public/_locales/*/messages.json', { eager: true, import: 'default' });
  it.each(Object.entries(locales))('%s: names YouTube only to say it is off', (_file, messages) => {
    const store = storeMessages(messages);
    expect(store.pageVideoHint).toEqual(messages.pageVideoHintStore);
    expect(Object.keys(store).filter((k) => /youtube/i.test(store[k].message))).toEqual(['youtubeOff']);
    expect(messages.pageVideoHint.message).toContain('YouTube');
  });
});

describe('firefoxManifest', () => {
  const m = firefoxManifest(manifest) as Manifest & { browser_specific_settings: { gecko: { id: string; strict_min_version: string; data_collection_permissions: { required: string[] } } } };

  it('runs the background script as an event page', () => {
    expect(m.background).toEqual({ scripts: ['background.js'], type: 'module' });
  });

  it('stays out of private windows, and only in Firefox', () => {
    expect(m.incognito).toBe('not_allowed');
    expect(manifest.incognito).toBeUndefined();
  });

  it('carries the add-on ID the native host allows', () => {
    expect(m.browser_specific_settings.gecko.id).toBe(FIREFOX_ID);
    expect(raw['../../src/Fluxer.Ipc/Protocol.cs']).toContain(`AllowedFirefoxIds = ["${FIREFOX_ID}"]`);
  });

  it('declares the data it hands to the app, on versions that ask the user for consent', () => {
    const { gecko } = m.browser_specific_settings;
    expect(gecko.data_collection_permissions.required).toEqual(['browsingActivity', 'websiteActivity', 'websiteContent']);
    expect(gecko.strict_min_version).toBe(FIREFOX_MIN_VERSION);
    expect(parseInt(FIREFOX_MIN_VERSION, 10)).toBeGreaterThanOrEqual(140);
  });

  it('drops Chromium-only keys and keeps permissions, content scripts and popup', () => {
    expect(m.key).toBeUndefined();
    expect(m.minimum_chrome_version).toBeUndefined();
    expect(m.permissions).toEqual(manifest.permissions);
    expect(m.host_permissions).toEqual(manifest.host_permissions);
    expect(m.content_scripts).toEqual(manifest.content_scripts);
    expect(m.action).toEqual(manifest.action);
    expect(m.version).toBe(manifest.version);
  });

  it('does not change the Chromium manifest', () => {
    expect(manifest.background.service_worker).toBe('background.js');
    expect(manifest.key).toBeDefined();
  });
});
