import { defineConfig } from 'vitest/config'

// Pure-module tests only: the transforms, the chart option builder and the wizard modules. No DOM, so `node` is
// enough and the suite stays fast (design A4: `environment: 'node'`).
export default defineConfig({
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
})
