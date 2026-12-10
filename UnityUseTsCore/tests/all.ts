/** In-process runner for the whole library: `node UnityUseTsCore/tests/all.ts`.
 *
 * Each test file also runs on its own (`node UnityUseTsCore/tests/client.test.ts`).
 * This one imports them all in a single process on purpose — the consumers'
 * `test` scripts call it, and spawning a child process per file fails with
 * EPERM in a restricted host sandbox.
 *
 * Order is by layer: wire codec → envelope → client → stamps → transport →
 * the boundary guard (which reads every source file above).
 */

export {} // dynamic imports only — without this the file is a script, and top-level await needs a module

await import('./protocol.test.ts')
await import('./envelope.test.ts')
await import('./client.test.ts')
await import('./time.test.ts')
await import('./transport.test.ts')
await import('./boundary.test.ts')
