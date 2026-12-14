#!/usr/bin/env node
/** Process wiring: argv, the real stdout/stderr, signals, the exit code. Everything
 * that decides WHAT gets printed lives in `run()`; this file only decides where. */

import { EXIT_INTERRUPTED, EXIT_TERMINATED, EXIT_UNITY } from './exitCodes.ts'
import type { CliIo, Style } from './io.ts'
import { run } from './run.ts'

const SGR: Record<Style, string> = { red: '\u001B[31m', dim: '\u001B[90m', yellow: '\u001B[33m' }
const SGR_RESET = '\u001B[39m'

/** stdout/stderr as line sinks. Every write is tracked so the process can be
 * exited right after the last line has left (process.exit would otherwise be
 * allowed to cut off a write still queued on a Windows pipe). */
function createProcessIo(): CliIo & { flush(): Promise<void> } {
  const colorizes = (stream: NodeJS.WriteStream): boolean =>
    stream.isTTY === true && process.env['NO_COLOR'] === undefined
  const pending = new Set<Promise<void>>()
  const send = (stream: NodeJS.WriteStream, text: string): void => {
    const done = new Promise<void>((resolve) => {
      stream.write(text, () => resolve())
    })
    pending.add(done)
    void done.then(() => pending.delete(done))
  }
  const write = (stream: NodeJS.WriteStream, text: string, style?: Style): void => {
    const body = style !== undefined && colorizes(stream) ? SGR[style] + text + SGR_RESET : text
    send(stream, `${body}\n`)
  }
  // A reader that hung up (`UnityUse help | head -1`) is not this process's error.
  // Console.WriteLine ignores it in the C# engine; without a listener it would crash here.
  process.stdout.on('error', () => {})
  process.stderr.on('error', () => {})
  return {
    out: (line, style) => write(process.stdout, line, style),
    write: (text) => send(process.stdout, text),
    err: (line, style) => write(process.stderr, line, style),
    flush: async () => {
      await Promise.all([...pending])
    },
  }
}

const io = createProcessIo()

/** Leave with `code` once everything printed so far has been handed to the OS. */
const exit = (code: number): void => {
  void io.flush().then(
    () => process.exit(code),
    () => process.exit(code),
  )
}

// Ctrl+C → 130 and SIGTERM → 143 (POSIX 128+N). The handler only exits: this CLI is
// stateless, and the Unity side recovers from the dropped connection by itself.
// On Windows SIGTERM is never delivered; `taskkill /F` (TerminateProcess) has no code.
process.on('SIGINT', () => exit(EXIT_INTERRUPTED))
process.on('SIGTERM', () => exit(EXIT_TERMINATED))

let code: number
try {
  code = await run(process.argv.slice(2), io)
} catch (error) {
  // run() reports command failures itself; an exception landing here is a bug in this CLI.
  const detail = error instanceof Error ? `${error.message}\n${error.stack ?? ''}` : String(error)
  io.err(`Error: unexpected CLI error (internal): ${detail}`, 'red')
  code = EXIT_UNITY
}
exit(code)
