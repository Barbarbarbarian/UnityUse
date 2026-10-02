import { defineConfig } from 'tsdown'

export default defineConfig([
  {
    entry: ['src/dsh/index.ts', 'src/core/index.ts'],
    outDir: 'lib',
    format: 'esm',
    dts: false,
    sourcemap: true,
    clean: true,
  },
])
