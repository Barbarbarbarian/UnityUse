import { defineConfig } from 'tsdown'

// Named entries pin the output paths: the core barrel now lives outside this
// package (`../UnityUseTsCore/src/core/`), and without names tsdown would
// mirror that path under lib/. `lib/core/index.js` must stay where it is — it
// is the package's `./core` export.
export default defineConfig([
  {
    entry: {
      'dsh/index': 'src/dsh/index.ts',
      'core/index': '../UnityUseTsCore/src/core/index.ts',
    },
    outDir: 'lib',
    format: 'esm',
    dts: false,
    sourcemap: true,
    clean: true,
  },
])
