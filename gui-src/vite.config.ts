import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import vuetify from 'vite-plugin-vuetify';

// The C# app serves the built files from ../gui/dist. During `npm run dev` the API calls go to the running app
// (start it with `make startup` or `dotnet run` in a second terminal).
export default defineConfig({
  plugins: [vue(), vuetify({ autoImport: true })],
  base: './',
  build: {
    outDir: '../gui/dist',
    emptyOutDir: true,
    chunkSizeWarningLimit: 1500,
  },
  server: {
    port: 5173,
    proxy: { '/api': 'http://127.0.0.1:5180' },
  },
});
