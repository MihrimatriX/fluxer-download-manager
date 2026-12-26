# Fluxer browser extension (Chromium and Firefox, MV3)

Captures browser downloads and context-menu actions and hands them to the Fluxer app through the
native messaging host. Message contracts: `src/protocol.ts` (mirrors `docs/ARCHITECTURE.md` §5.2).

## Build & test

```sh
npm install
npm run build   # icons + type-check + Vite → dist/ (loadable unpacked extension), dist-store/ and dist-firefox/
npm run store   # store/ zips: Chrome Web Store / Edge Add-ons (dist-store/ without "key") and addons.mozilla.org
npm test        # Vitest unit tests
node ../tools/e2e-extension.mjs          # end-to-end in a throw-away Chrome profile (DevTools pipe)
node ../tools/e2e-extension.mjs --send   # also sends to the app: dev instance + a dev host registration only
node ../tools/e2e-extension.mjs --chrome /path/to/chromium --headless   # Linux/CI (adds --no-sandbox as root)
```

## Load unpacked

1. Open `chrome://extensions` (or `edge://extensions`), enable **Developer mode**.
2. **Load unpacked** → select `extension/dist`.

Firefox (140+): `about:debugging` → **This Firefox** → **Load Temporary Add-on…** → `extension/dist-firefox/manifest.json`.

## Store build (no YouTube)

The Chrome Web Store rejects extensions that help download YouTube videos, so `dist-store/` is built with
`__YOUTUBE__ = false` (`vite.config.ts`). `offLimits()` in `src/youtube.ts` then keeps YouTube pages, embedded players,
links and streams from being sent: no video button there, no page card in the popup, and menu items answer with a notice.
`scripts/store.mjs` swaps the text that names YouTube. `dist/` and `dist-firefox/` work on YouTube as usual.
`dist-store/` keeps the `key`, so it can be loaded unpacked in place of `dist/`.

## Firefox

The code is shared; only the manifest differs (`scripts/manifest.mjs`, unit-tested in `src/manifest.test.ts`):
no `key`/`minimum_chrome_version`, the background script runs as an event page (`background.scripts`) instead of a
service worker, `incognito` is `not_allowed` (Mozilla forbids storing data from private windows, and Fluxer keeps its
downloads in a list), and `browser_specific_settings.gecko` carries the add-on ID. The extension uses the `chrome.*`
namespace, which Firefox MV3 provides with promises. `DownloadItem.finalUrl` does not exist there; capture already
falls back to `url`.

## IDs

- Extension ID (fixed by the `key` in `public/manifest.json`): `dckkomckipcaglacbgfmbgmapfckpkja` (also in `extension-id.txt`).
  The host manifest's `allowed_origins` must contain `chrome-extension://dckkomckipcaglacbgfmbgmapfckpkja/`.
  Store builds get different IDs; add them at publish time.
- Firefox add-on ID: `fluxer@fluxer-download-manager` (`Protocol.AllowedFirefoxIds`). Firefox reads its own host
  manifest (`com.fluxer.host.firefox.json`, `allowed_extensions`) from `HKCU\Software\Mozilla\NativeMessagingHosts`.
- Native messaging host name: `com.fluxer.host`.

## Layout

- `src/background.ts` – service worker: download capture (asks on the page first, see the toast below), context menus
  (download, night queue, all links on the page), notifications, the "sent today" counter. A download's tab is the one
  its link navigated (recent frame navigations by URL; the opener for target=_blank), else the active tab. The video
  button and the context menu send from the video's own frame: an embedded player's streams, or its embed URL for
  yt-dlp, with the top page as referrer.
- `src/capture.ts` – pure capture decision (incl. per-site exclusion), toast/ask decision, daily counter and message
  building (unit-tested).
- `src/collector.ts` – generic page resource collector (unit-tested, no site-specific code).
- `src/media.ts` – media sniffing from response headers: progressive files and HLS/DASH manifests; segments,
  tiny files and YouTube range requests are ignored, script-fetched numbered pieces (CMAF `seg-1.mp4` …) are
  recognised as a series and dropped, and an HLS master (read once by the service worker) hides its variant and
  audio playlists and carries its best resolution. `addHit` returns null when nothing changed, so live playlists
  and range reads cost no storage write (unit-tested).
- `src/youtube.ts` – what the store build leaves alone (unit-tested).
- `src/videofind.ts` – the `<video>` under the pointer, through overlays and open or closed shadow roots
  (`chrome.dom.openOrClosedShadowRoot` / Firefox's `openOrClosedShadowRoot`) (unit-tested).
- `src/batch.ts` – batch download: page links → typed file list and filters (unit-tested).
- `src/content.ts` – content script (classic IIFE build): Alt-key bypass tracking, resource collection, and the
  "Download with Fluxer" button over videos and the capture toast ("Fluxer caught a download", 3 s countdown, "Leave in
  browser"); both in closed shadow roots, constructed stylesheets, no innerHTML.
- `src/popup/` – toolbar popup: capture switch + per-site off, Downloads (live list: pause/resume/folder, open/remove
  on hover, name → details; paste link), This page (the page's video via yt-dlp, captured media, batch download with
  type filters), Settings behind the header button.
- `src/locales.test.ts` – every message key in use exists in every locale.
- `public/` – manifest, `_locales/{en,tr}`, icons (generated by `scripts/icons.mjs`).

Hold **Alt** while clicking a link to leave that download to the browser.
