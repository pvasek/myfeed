import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  build: { assetsInlineLimit: 0, outDir: '../src/YourFeed.Web/wwwroot', emptyOutDir: false },
  server: { proxy: { '/api': 'http://localhost:5080', '/images': 'http://localhost:5080' } },
  test: { css: false, environment: 'jsdom', globals: true },
});
