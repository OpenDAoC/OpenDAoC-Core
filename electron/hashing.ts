import { blake3 } from "@noble/hashes/blake3.js";
import { bytesToHex, utf8ToBytes } from "@noble/hashes/utils.js";
import { createReadStream } from "node:fs";

export function blake3Text(text: string): string {
  return bytesToHex(blake3(utf8ToBytes(text)));
}

export function keyedBlake3Text(key: Uint8Array, text: string): string {
  if (key.byteLength !== 32)
    throw new Error("BLAKE3 key must be exactly 32 bytes");
  return bytesToHex(blake3(utf8ToBytes(text), { key }));
}

export async function blake3File(file: string): Promise<string> {
  const hash = blake3.create();
  for await (const chunk of createReadStream(file))
    hash.update(chunk as Uint8Array);
  return bytesToHex(hash.digest());
}
