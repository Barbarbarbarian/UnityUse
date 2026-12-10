/** Barrel for the runtime-agnostic protocol core.
 *
 * Everything reachable from here is runtime-agnostic by contract
 * (enforced by tests/boundary.test.ts). Consumers import the individual
 * modules by path — there is no npm package, by design.
 */
export * from './protocol.ts'
export * from './envelope.ts'
export * from './connection.ts'
export * from './client.ts'
export * from './time.ts'
