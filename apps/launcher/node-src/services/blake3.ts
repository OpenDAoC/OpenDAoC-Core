import { blake3 } from "@noble/hashes/blake3.js";
import { createReadStream } from "node:fs";
import { createBLAKE3, type IHasher } from "hash-wasm";

// Each in-flight file owns its state. Reuse instances across files without
// retaining an unbounded number after unusually large concurrent batches.
const idleFileHashers: IHasher[] = [];
const MAX_IDLE_FILE_HASHERS = 4;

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
  const hash = idleFileHashers.pop() ?? (await createBLAKE3());
  try {
    hash.init();
    for await (const chunk of createReadStream(file, {
      highWaterMark: 256 * 1024,
    })) {
      hash.update(chunk as Buffer);
    }
    return hash.digest("hex");
  } finally {
    if (idleFileHashers.length < MAX_IDLE_FILE_HASHERS)
      idleFileHashers.push(hash);
  }
}

export const blake3HwidHashes = {
  hashText: blake3Text,
  keyedHashText: keyedBlake3Text,
};
