import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig(({ command }) => ({
  // Every push to main is built and deployed at once, so the time of the build is the time of the release.
  define: command === 'build' ? { 'import.meta.env.VITE_RELEASED': JSON.stringify(new Date().toISOString()) } : {},
  plugins: [react()],
  build: { assetsInlineLimit: 0, outDir: '../src/MyFeed.Web/wwwroot', emptyOutDir: false },
  server: { proxy: { '/api': 'http://localhost:5080', '/images': 'http://localhost:5080' } },
  test: { css: false, environment: 'jsdom', globals: true },
}));
