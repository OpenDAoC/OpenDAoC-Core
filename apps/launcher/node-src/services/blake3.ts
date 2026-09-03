import { blake3 } from "@noble/hashes/blake3.js";
import { createReadStream } from "node:fs";

function hex(bytes: Uint8Array): string {
  return Buffer.from(bytes).toString("hex");
}

export function blake3Text(text: string): string {
  return hex(blake3(new TextEncoder().encode(text)));
}

export function keyedBlake3Text(key: Uint8Array, text: string): string {
  if (key.byteLength !== 32)
    throw new Error("BLAKE3 key must contain exactly 32 bytes.");
  return hex(blake3(new TextEncoder().encode(text), { key }));
}

export async function blake3File(file: string): Promise<string> {
  const hash = blake3.create();
  for await (const chunk of createReadStream(file)) {
    hash.update(chunk as Buffer);
  }
  return hex(hash.digest());
}

export const blake3HwidHashes = {
  hashText: blake3Text,
  keyedHashText: keyedBlake3Text,
};
