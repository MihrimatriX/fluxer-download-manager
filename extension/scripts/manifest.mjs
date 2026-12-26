// Manifest variants derived from public/manifest.json (the Chromium dev build, which keeps "key").
//   storeManifest:   Chrome Web Store / Edge Add-ons; the stores assign their own IDs and reject "key".
//   firefoxManifest: Firefox (MV3). No service workers there, so the same background.js runs as an
//                    event page; the add-on ID must match Protocol.AllowedFirefoxIds on the app side.

export const FIREFOX_ID = 'fluxer@fluxer-download-manager';

// 140 is the first version with the built-in data consent below; older ones would need a consent page of our own.
export const FIREFOX_MIN_VERSION = '140.0';

export function storeManifest(manifest) {
  const { key: _key, ...rest } = manifest;
  return rest;
}

/** Store texts: "pageVideoHintStore", which leaves YouTube out, takes the place of "pageVideoHint". */
export function storeMessages({ pageVideoHintStore, ...rest }) {
  return { ...rest, pageVideoHint: pageVideoHintStore };
}

export function firefoxManifest(manifest) {
  const { key: _key, minimum_chrome_version: _min, background, ...rest } = manifest;
  return {
    ...rest,
    background: { scripts: [background.service_worker], type: background.type },
    // Mozilla forbids storing data from private windows, and Fluxer keeps every download in its list.
    incognito: 'not_allowed',
    browser_specific_settings: {
      gecko: {
        id: FIREFOX_ID,
        strict_min_version: FIREFOX_MIN_VERSION,
        // Required by AMO; Firefox shows it and asks at install. Mozilla counts data handed to a native app as
        // transmitted, so "none" would be wrong: download and page addresses, cookies (websiteContent), and the
        // download itself (websiteActivity) go to Fluxer on this computer, and nowhere else.
        data_collection_permissions: { required: ['browsingActivity', 'websiteActivity', 'websiteContent'] },
      },
    },
  };
}
