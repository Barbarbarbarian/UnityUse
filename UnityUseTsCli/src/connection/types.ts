/** The connection layer's data shapes (UnityUseCore's ConnectionModels). */

/** One Unity instance as the scanners see it — a local named pipe or a remote TCP endpoint. */
export interface PipeInfo {
  name: string
  projectName: string
  /** Remote TCP host; null for a local named pipe. */
  host: string | null
  /** Remote TCP port; null for a local named pipe. */
  port: number | null
  /** Wire protocol version, from the UDP beacon; 1 for local pipes and old Players. */
  version: number
  // ── enrichment: null until probed ──
  /** Unity project root (the folder that holds Assets); a build's path for a Runtime Player. */
  projectPath: string | null
  unityVersion: string | null
  /** true = Editor, false = Runtime Player. */
  isEditor: boolean | null
  /** null = not probed yet. false = the socket exists but nothing answers — a
   * blocked or half-dead process, which is a state worth showing. */
  responding: boolean | null
}

export function isRemote(pipe: PipeInfo): boolean {
  return pipe.host !== null && pipe.host !== '' && pipe.port !== null
}

/** An addon as UnityUseCore's AddonInfo model carries it (and serializes it, in
 * this property order). */
export interface AddonInfo {
  readonly path: string
  readonly name: string
  readonly description: string | null
  readonly category: string | null
  readonly parameters: readonly AddonParameter[] | null
}

export interface AddonParameter {
  readonly name: string
  readonly type: string
  readonly defaultValue: string | null
  readonly description: string | null
}

/** What `ping` reports about an instance (Unity's PingResult). */
export interface PingResult {
  readonly status: string | null
  readonly timestamp: string | null
  readonly unityVersion: string | null
  readonly renderPipeline: string | null
  readonly currentScene: string | null
  readonly isPlaying: boolean
  /** Application.runInBackground — when false, Play mode pauses as soon as the Editor loses focus. */
  readonly runInBackground: boolean
  readonly editorInteractionMode: string | null
  readonly packageIsLink: boolean | null
  readonly packagePath: string | null
  readonly projectPath: string | null
  /** Editor (true) or Runtime Player (false). */
  readonly isEditor: boolean
  readonly addons: AddonInfo[] | null
}

export interface ConnectResult {
  readonly success: boolean
  readonly projectName: string | null
  readonly unityVersion: string | null
  readonly renderPipeline: string | null
  readonly currentScene: string | null
  readonly isPlaying: boolean
  readonly runInBackground: boolean
  readonly editorInteractionMode: string | null
  readonly packageIsLink: boolean | null
  readonly packagePath: string | null
  readonly projectPath: string | null
  readonly isEditor: boolean
  readonly addons: AddonInfo[] | null
  readonly error: string | null
}
