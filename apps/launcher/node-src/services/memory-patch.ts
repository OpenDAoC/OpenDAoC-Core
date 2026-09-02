export interface BytePatch {
  name: string;
  signature: readonly (number | null)[];
  changes: ReadonlyMap<number, number> | Readonly<Record<number, number>>;
}

export function findSignature(
  data: Uint8Array,
  signature: readonly (number | null)[],
): number[] {
  if (signature.length === 0) return [0];
  if (
    signature.some(
      (byte) =>
        byte !== null && (!Number.isInteger(byte) || byte < 0 || byte > 255),
    )
  )
    throw new Error("Patch signature contains an invalid byte.");
  const matches: number[] = [];
  for (let offset = 0; offset <= data.length - signature.length; offset++) {
    if (
      signature.every(
        (byte, index) => byte === null || byte === data[offset + index],
      )
    )
      matches.push(offset);
  }
  return matches;
}

function patchChanges(changes: BytePatch["changes"]): [number, number][] {
  const entries =
    changes instanceof Map
      ? [...changes.entries()]
      : Object.entries(changes).map(
          ([offset, value]) => [Number(offset), value] as [number, number],
        );
  for (const [offset, value] of entries) {
    if (
      !Number.isSafeInteger(offset) ||
      offset < 0 ||
      !Number.isInteger(value) ||
      value < 0 ||
      value > 255
    )
      throw new Error("Patch contains an invalid offset or byte.");
  }
  return entries;
}

/** Pure portion shared by Win32 ReadProcessMemory and Linux process_vm_writev adapters. */
export function applyPatchToBuffer(
  data: Uint8Array,
  patch: BytePatch,
): { data: Uint8Array; foundAt: number } {
  const matches = findSignature(data, patch.signature);
  if (matches.length === 0)
    throw new Error(`Signature not found for patch '${patch.name}'.`);
  if (matches.length > 1)
    throw new Error(`Multiple signatures found for patch '${patch.name}'.`);
  const foundAt = matches[0];
  const output = data.slice();
  for (const [offset, value] of patchChanges(patch.changes)) {
    const target = foundAt + offset;
    if (target >= output.length)
      throw new Error(
        `Patch '${patch.name}' writes outside the scanned memory segment.`,
      );
    output[target] = value;
  }
  return { data: output, foundAt };
}
