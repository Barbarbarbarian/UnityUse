/** Build identity: what the `version` command reports.
 *
 * tsdown.config.ts REPLACES this module's content while bundling, so the shipped
 * bundle carries the package version and the commit it was built from. (The
 * bundler's own `define` / `env` options are listed in tsdown's types but silently
 * do nothing in the pinned version — the replacement plugin does not depend on
 * them.) From unbundled sources — tests, `node src/main.ts` — the placeholders
 * below are what you get.
 */

export const VERSION = '0.0.0-dev'
export const BUILD = '0.0.0-dev+unbuilt.ts'
