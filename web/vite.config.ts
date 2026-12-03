import { svelte } from '@sveltejs/vite-plugin-svelte'
import { defineConfig } from 'vite'

const target = 'http://127.0.0.1:' + (process.env.PCC_PORT ?? '47100')

export default defineConfig({
  plugins: [svelte()],
  build: { outDir: '../src/Pcc/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 900 },
  server: { proxy: { '/api': target, '/ws': { target, ws: true } } },
})
