import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import { VitePWA } from 'vite-plugin-pwa'

// https://vite.dev/config/
export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    // Service worker (Workbox): caches the app's own files (HTML, JS, CSS, fonts, icons)
    // so the gate scanner page opens even with NO connection at the venue.
    // API data is NOT cached here: the scanner keeps its ticket list in IndexedDB
    // (lib/offlineScanner.ts), and everything else must always be live.
    VitePWA({
      registerType: 'autoUpdate', // a new deploy replaces the old cached files on the next visit
      injectRegister: 'auto',
      manifest: false, // we keep our own public/manifest.webmanifest
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,woff2}'],
        // Opening /scan (or any page) offline serves the cached index.html; React Router does the rest.
        navigateFallback: '/index.html',
        navigateFallbackDenylist: [/^\/api\//, /^\/hubs\//, /^\/uploads\//],
      },
    }),
  ],
  server: {
    // The API's CORS policy allows exactly this origin (http://localhost:5173).
    port: 5173,
    strictPort: true,
  },
})
