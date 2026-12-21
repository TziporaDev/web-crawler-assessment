import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react()],
  server: {
    // The browser calls /api on the same origin, so the API needs no CORS settings.
    proxy: { '/api': 'http://localhost:8080' },
  },
})
