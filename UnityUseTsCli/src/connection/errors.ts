/** The failure kinds the C# clients tell apart (UnityUseCore's
 * ProtocolExceptions.cs and TransientPipeError.cs). Which kind an error is
 * decides whether a command may be retried and what `error.type` its envelope
 * carries, so every layer throws one of these — never a bare string. */

/** Frame format / serialization violation, or an over-size request or response.
 * The connection is out of sync: drop it. */
export class ProtocolError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'ProtocolError'
  }
}

/** The command was sent and no answer came in time. It may already have run (or
 * still be queued) on the Unity side — never retry blindly. */
export class ResponseTimeoutError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'ResponseTimeoutError'
  }
}

/** The command was sent and the link died before the answer arrived. Same
 * promise as {@link ResponseTimeoutError}: the command may already have run. */
export class ResponseReceiveError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'ResponseReceiveError'
  }
}

/** An I/O-level failure from BEFORE the command was sent, or a connect timeout.
 * The command definitely did not run, so a single automatic retry is safe. */
export class TransientConnectionError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'TransientConnectionError'
  }
}

/** The message of anything that was thrown at us. */
export function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
