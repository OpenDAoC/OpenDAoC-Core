// Reader and writer for DAoC MPAK archives (.mpk / .npk), following
// zoneeditor/tinympk/MpkArchive.cs:
//   "MPAK" + version byte, then a 16-byte header XOR'd with each byte's index
//   (dir CRC, dir size, name size, file count), zlib archive name, zlib directory
//   of 284-byte entries, then the concatenated zlib payloads.
import { closeSync, openSync, readSync } from 'node:fs'
import { open, readFile } from 'node:fs/promises'
import { deflateSync, inflateSync } from 'node:zlib'

const DIR_ENTRY_SIZE = 0x11c
const NAME_FIELD_SIZE = 256

export type MpkEntry = { name: string; size: number; timestamp: number; memoryOffset: number; readonly data: Buffer }
export type MpkArchive = { name: string; entries: Map<string, MpkEntry> }

export function parseMpk(buf: Buffer): MpkArchive {
  return parseMpkDirectory(buf, null)
}

// `payload(offset, length)`: an entry's compressed bytes when `buf` holds only the header and directory (openMpk).
function parseMpkDirectory(buf: Buffer, payload: ((offset: number, length: number) => Buffer) | null): MpkArchive {
  if (buf.length < 21 || buf.toString('latin1', 0, 4) !== 'MPAK') throw new Error('Not an MPAK archive')
  const header = Buffer.alloc(16)
  for (let i = 0; i < 16; i++) header[i] = buf[5 + i] ^ i
  const dirSize = header.readUInt32LE(4)
  const nameSize = header.readUInt32LE(8)
  const count = header.readUInt32LE(12)
  let pos = 21
  const name = inflateSync(buf.subarray(pos, pos + nameSize)).toString('utf8')
  pos += nameSize
  const dir = inflateSync(buf.subarray(pos, pos + dirSize))
  pos += dirSize
  const data = buf.subarray(pos)
  const entries = new Map<string, MpkEntry>()
  for (let i = 0; i < count; i++) {
    const e = dir.subarray(i * DIR_ENTRY_SIZE, (i + 1) * DIR_ENTRY_SIZE)
    const end = e.indexOf(0)
    const fileName = e.toString('utf8', 0, end < 0 || end > NAME_FIELD_SIZE ? NAME_FIELD_SIZE : end)
    const size = e.readUInt32LE(268)
    const offset = e.readUInt32LE(272)
    const csize = e.readUInt32LE(276)
    const compressed = payload ? null : data.subarray(offset, offset + csize)
    let cached: Buffer | undefined
    entries.set(fileName.toLowerCase(), {
      name: fileName,
      size,
      timestamp: e.readUInt32LE(256),
      memoryOffset: e.readUInt32LE(264),
      // Some tools store empty files with no zlib stream at all.
      get data() {
        return (cached ??= size === 0 ? Buffer.alloc(0) : inflateSync(compressed ?? payload!(offset, csize)))
      },
    })
  }
  return { name, entries }
}

export async function loadMpk(path: string) {
  return parseMpk(await readFile(path))
}

// An archive read from its file only as far as it is used: the header and directory now, each entry's payload when its
// `data` is first read (one positional read; then kept, as parseMpk's). The figure skins alone are 175 archives /
// 360 MB, of which a zone's figures use a few MB; reading them whole cost seconds and kept them all in memory.
export async function openMpk(path: string): Promise<MpkArchive> {
  const fh = await open(path, 'r')
  let head: Buffer
  try {
    const first = Buffer.alloc(21)
    await fh.read(first, 0, 21, 0)
    if (first.toString('latin1', 0, 4) !== 'MPAK') throw new Error('Not an MPAK archive')
    const header = Buffer.alloc(16)
    for (let i = 0; i < 16; i++) header[i] = first[5 + i] ^ i
    const size = 21 + header.readUInt32LE(8) + header.readUInt32LE(4)
    head = Buffer.alloc(size)
    const { bytesRead } = await fh.read(head, 0, size, 0)
    if (bytesRead < size) throw new Error('Truncated MPAK archive')
  } finally {
    await fh.close()
  }
  const dataStart = head.length
  return parseMpkDirectory(head, (offset, length) => {
    const buf = Buffer.alloc(length)
    const fd = openSync(path, 'r')
    try { readSync(fd, buf, 0, length, dataStart + offset) } finally { closeSync(fd) }
    return buf
  })
}

// Writes entries in the given order. The archive name must match the file name: the
// client looks archives up by it.
//
// Memory offsets: game1127.dll reads each payload's position in its inflated in-memory
// archive from the directory. Mythic's original archives store 0 for every entry, while
// tinympk-packed ones store the running uncompressed size (MpkArchive.Write says zeros
// break its archives). Both load, so callers pass the convention of the archive they are
// replacing and an edited archive differs from the original only in the edited files.
export function writeMpk(
  archiveName: string,
  entries: { name: string; timestamp: number; data: Buffer }[],
  memoryOffsets: 'cumulative' | 'zero' = 'cumulative',
) {
  const dir = Buffer.alloc(entries.length * DIR_ENTRY_SIZE)
  const payloads: Buffer[] = []
  let offset = 0
  let memoryOffset = 0
  entries.forEach((entry, i) => {
    const nameBytes = Buffer.from(entry.name, 'utf8')
    if (nameBytes.length > NAME_FIELD_SIZE - 1) throw new Error(`Entry name too long: ${entry.name}`)
    const compressed = deflateSync(entry.data, { level: 9 })
    const at = i * DIR_ENTRY_SIZE
    nameBytes.copy(dir, at)
    dir.writeUInt32LE(entry.timestamp >>> 0, at + 256)
    dir.writeUInt32LE(4, at + 260)
    dir.writeUInt32LE(memoryOffsets === 'zero' ? 0 : memoryOffset, at + 264)
    dir.writeUInt32LE(entry.data.length, at + 268)
    dir.writeUInt32LE(offset, at + 272)
    dir.writeUInt32LE(compressed.length, at + 276)
    dir.writeUInt32LE(crc32(compressed), at + 280)
    payloads.push(compressed)
    offset += compressed.length
    memoryOffset += entry.data.length
  })
  const compressedDir = deflateSync(dir, { level: 9 })
  const compressedName = deflateSync(Buffer.from(archiveName, 'utf8'), { level: 9 })
  const header = Buffer.alloc(16)
  header.writeUInt32LE(crc32(compressedDir), 0)
  header.writeUInt32LE(compressedDir.length, 4)
  header.writeUInt32LE(compressedName.length, 8)
  header.writeUInt32LE(entries.length, 12)
  for (let i = 0; i < 16; i++) header[i] ^= i
  return Buffer.concat([Buffer.from('MPAK', 'latin1'), Buffer.from([2]), header, compressedName, compressedDir, ...payloads])
}

const CRC_TABLE = (() => {
  const table = new Uint32Array(256)
  for (let i = 0; i < 256; i++) {
    let c = i
    for (let j = 0; j < 8; j++) c = c & 1 ? (c >>> 1) ^ 0xedb88320 : c >>> 1
    table[i] = c >>> 0
  }
  return table
})()

export function crc32(data: Uint8Array) {
  let crc = 0xffffffff
  for (let i = 0; i < data.length; i++) crc = (crc >>> 8) ^ CRC_TABLE[(crc ^ data[i]) & 0xff]
  return (crc ^ 0xffffffff) >>> 0
}
