/** Barrel for the extractable core — the future standalone client package.
 *
 * Everything reachable from here is runtime-agnostic by contract
 * (enforced by tests/core/boundary.test.ts).
 */
export * from './protocol.ts'
export * from './envelope.ts'
export * from './connection.ts'
export * from './client.ts'
