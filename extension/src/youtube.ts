// The Chrome Web Store rejects extensions that help download YouTube videos, so the store build
// (`vite --mode store`, dist-store/) leaves YouTube alone; every other build works there as usual.
// Pure and without imports: the content script carries it into every page.

/** Set by vite.config.ts: false in the store build. */
declare const __YOUTUBE__: boolean;

const HOSTS = /(^|\.)(youtube\.com|youtu\.be|youtube-nocookie\.com|youtubekids\.com|youtube\.googleapis\.com|googlevideo\.com)\.?$/;

/** A YouTube page, embedded player, short link or video stream. Thumbnails (ytimg.com) are plain images. */
export function isYouTube(url: string | undefined): boolean {
  if (!url) return false;
  try {
    const u = new URL(url);
    return /^https?:$/.test(u.protocol) && HOSTS.test(u.hostname);
  } catch {
    return false;
  }
}

/** Must this build leave `url` alone? */
export const offLimits = (url: string | undefined): boolean => !__YOUTUBE__ && isYouTube(url);
