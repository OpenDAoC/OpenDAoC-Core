import { blake3 } from "@noble/hashes/blake3.js";
import { bytesToHex, utf8ToBytes } from "@noble/hashes/utils.js";
export { blake3File } from "../node-src/services/blake3.ts";

export function blake3Text(text: string): string {
  return bytesToHex(blake3(utf8ToBytes(text)));
}

export function keyedBlake3Text(key: Uint8Array, text: string): string {
  if (key.byteLength !== 32)
    throw new Error("BLAKE3 key must be exactly 32 bytes");
  return bytesToHex(blake3(utf8ToBytes(text), { key }));
}
