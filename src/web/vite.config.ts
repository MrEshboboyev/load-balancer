import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  build: {
    rollupOptions: {
      output: {
        // Cache Three's core independently of changes to the cockpit shaders.
        manualChunks(id) {
          if (id.endsWith('/three/build/three.core.js')) return 'three-core'
        }
      }
    }
  },
  server: {
    proxy: {
      '/api': { target: 'http://127.0.0.1:5080', ws: true, changeOrigin: true }
    }
  }
})
