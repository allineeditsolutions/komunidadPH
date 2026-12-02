import { defineConfig } from 'vite'
import { fileURLToPath } from 'node:url'

export default defineConfig({
  base: '/onboarding/',
  build: {
    outDir: fileURLToPath(new URL('../../Komunidad.Api/wwwroot/onboarding', import.meta.url)),
    emptyOutDir: true,
  },
})
