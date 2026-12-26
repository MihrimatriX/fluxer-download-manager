import { defineConfig } from 'vite';

// Two builds into dist/:
//   default:        background service worker (ES module) + popup, copies public/ (manifest, _locales, icons)
//   --mode content: content script as a classic IIFE (content scripts can't be ES modules)
// and the same two, --mode store and --mode store-content, into dist-store/ without YouTube (src/youtube.ts).
export default defineConfig(({ mode }) => {
  const store = mode.startsWith('store');
  const outDir = store ? '../dist-store' : '../dist';
  const define = { __YOUTUBE__: JSON.stringify(!store) };
  return mode.endsWith('content')
    ? {
        root: 'src',
        define,
        publicDir: false,
        build: {
          outDir,
          emptyOutDir: false,
          lib: { entry: 'content.ts', formats: ['iife'], name: 'fluxerContent', fileName: () => 'content.js' },
        },
      }
    : {
        root: 'src',
        define,
        publicDir: '../public',
        cacheDir: '../node_modules/.vite',
        base: '/',
        build: {
          outDir,
          emptyOutDir: true,
          modulePreload: false,
          rollupOptions: {
            input: { background: 'src/background.ts', popup: 'src/popup/index.html' },
            output: { entryFileNames: '[name].js', chunkFileNames: 'assets/shared-[hash].js', assetFileNames: 'assets/[name]-[hash][extname]' },
          },
        },
      };
});
