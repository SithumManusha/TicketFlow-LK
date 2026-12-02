import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    // The API's CORS policy allows exactly this origin (http://localhost:5173).
    port: 5173,
    strictPort: true,
  },
})
