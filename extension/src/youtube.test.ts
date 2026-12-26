import { describe, expect, it } from 'vitest';
import { isYouTube, offLimits } from './youtube';

describe('isYouTube', () => {
  it.each([
    'https://www.youtube.com/watch?v=abc', 'https://m.youtube.com/shorts/abc', 'https://music.youtube.com/', 'http://youtube.com',
    'https://youtu.be/abc', 'https://www.youtube-nocookie.com/embed/abc', 'https://www.youtubekids.com/',
    'https://youtube.googleapis.com/v/abc', 'https://rr3---sn-abc.googlevideo.com/videoplayback?itag=22', 'https://WWW.YouTube.com./watch',
  ])('%s', (url) => expect(isYouTube(url)).toBe(true));

  it.each([
    undefined, '', 'not a url', 'https://vimeo.com/1', 'https://notyoutube.com/watch', 'https://youtube.com.example.org/',
    'https://example.org/?u=https://www.youtube.com/', 'https://i.ytimg.com/vi/abc/hq.jpg', 'https://www.googleapis.com/',
    'magnet:?xt=urn:btih:abc', 'blob:https://www.youtube.com/abc',
  ])('not %s', (url) => expect(isYouTube(url)).toBe(false));
});

describe('offLimits', () => {
  it('holds nothing back outside the store build', () => {
    expect(offLimits('https://www.youtube.com/watch?v=abc')).toBe(false);
  });
});
