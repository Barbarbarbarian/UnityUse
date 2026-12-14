/** In-process runner for the CLI's whole suite: `pnpm test` (= `node tests/all.ts`).
 *
 * Same style as UnityUseTsCore/tests/all.ts: Node's native TS type stripping, no
 * build, no child process — `node --test` / `tsx` spawn workers and fail with EPERM
 * in a restricted host sandbox.
 *
 * Order is by layer: the shared library's contract tests and boundary guard first,
 * then this engine's units (arguments, the connection layer, getting a connected
 * instance), then the golden replay against the C# engine's output. The connection
 * tests talk to scripted instances (tests/fake-unity.ts) over real named pipes.
 */

export {} // dynamic imports only — without this the file is a script, and top-level await needs a module

await import('../../UnityUseTsCore/tests/protocol.test.ts')
await import('../../UnityUseTsCore/tests/envelope.test.ts')
await import('../../UnityUseTsCore/tests/client.test.ts')
await import('../../UnityUseTsCore/tests/time.test.ts')
await import('../../UnityUseTsCore/tests/transport.test.ts')
await import('../../UnityUseTsCore/tests/boundary.test.ts')
await import('./jsonText.test.ts')
await import('./jsonElement.test.ts')
await import('./envelope.test.ts')
await import('./dotnetNumber.test.ts')
await import('./dotnetText.test.ts')
await import('./scriptTools.test.ts')
await import('./moreTools.test.ts')
await import('./args.test.ts')
await import('./cli.test.ts')
await import('./pipeName.test.ts')
await import('./pairing.test.ts')
await import('./config.test.ts')
await import('./connection.test.ts')
await import('./autoConnect.test.ts')
await import('./golden.test.ts')
