// The client the viewer reads is two folders layered: DAOC_CLIENT_DIR (the btclient clone,
// which holds only Blackthorn's changed and added files) over DAOC_BASE_DIR (the full
// install the real client runs from). A relative path resolves to the client folder when
// it exists there, else to the base; directory listings merge both, client entries winning
// on (case-insensitive) name clashes. Without a base this is the client folder alone.
// Nothing here writes: edits are committed to btclient (see btclient.ts), never to either folder.
import { existsSync, readdirSync, statSync } from 'node:fs'
import { isAbsolute, join, relative, resolve } from 'node:path'

export type ClientFiles = ReturnType<typeof createClientFiles>

export function createClientFiles(clientDir: string, baseDir?: string | null) {
  const root = resolve(clientDir)
  const base = baseDir ? resolve(baseDir) : null
  const roots = base && base.toLowerCase() !== root.toLowerCase() ? [root, base] : [root]

  // `rel` may also be a path already under one of the roots (e.g. a directory a listing returned).
  const relOf = (path: string) => {
    if (!isAbsolute(path)) return path
    for (const r of roots) {
      const p = relative(r, path)
      if (!p.startsWith('..') && !isAbsolute(p)) return p
    }
    return relative(root, path)
  }

  // Where `rel` actually is, or null when neither folder has it.
  function resolvePath(rel: string): string | null {
    const p = relOf(rel)
    for (const r of roots) {
      const abs = join(r, p)
      if (existsSync(abs)) return abs
    }
    return null
  }

  // Merged listing of a directory: lower-cased name -> absolute path, client first.
  function list(dir: string): Map<string, string> {
    const p = relOf(dir)
    const out = new Map<string, string>()
    for (const r of roots) {
      const abs = join(r, p)
      let names: string[]
      try { if (!statSync(abs).isDirectory()) continue; names = readdirSync(abs) } catch { continue }
      for (const name of names) {
        const lower = name.toLowerCase()
        if (!out.has(lower)) out.set(lower, join(abs, name))
      }
    }
    return out
  }

  return {
    root, base, roots,
    // A path relative to whichever folder holds it, with forward slashes (as btclient spells paths).
    rel: (path: string) => relOf(path).replace(/\\/g, '/'),
    resolve: resolvePath,
    // Like resolve, but a missing file still gets a path (in the client folder) so reads fail with ENOENT.
    path: (rel: string) => resolvePath(rel) ?? join(root, relOf(rel)),
    exists: (rel: string) => resolvePath(rel) !== null,
    list,
    // Case-insensitive lookup of one entry of a directory.
    find: (dir: string, name: string) => list(dir).get(name.toLowerCase()) ?? null,
  }
}

// The client the server reads, from DAOC_CLIENT_DIR layered over DAOC_BASE_DIR.
export function clientFilesFromEnv(env: NodeJS.ProcessEnv = process.env) {
  return env.DAOC_CLIENT_DIR ? createClientFiles(env.DAOC_CLIENT_DIR, env.DAOC_BASE_DIR || null) : null
}
