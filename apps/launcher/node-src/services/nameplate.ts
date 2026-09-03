export const FIXED_PLAYER_NAMEPLATE_RANGE = 1200;
export const NAMEPLATE_MONSTER_RANGE_MIN = 1200;
export const NAMEPLATE_MONSTER_RANGE_MAX = 4000;
const HOOK_VA = 0x00488ea1,
  CAVE_VA = 0x005dfbae,
  PLAYER_CONST_VA = 0x005dfbe8,
  MONSTER_CONST_VA = 0x005dfbec;
const CALL_TARGET_VA = 0x004742ab,
  RETURN_VA = 0x00488ec0;

function rel32(from: number, to: number): number[] {
  const bytes = Buffer.alloc(4);
  bytes.writeInt32LE(to - (from + 5));
  return [...bytes];
}
function jump(opcode: number, from: number, to: number): number[] {
  return [opcode, ...rel32(from, to)];
}
function f32(value: number): number[] {
  const bytes = Buffer.alloc(4);
  bytes.writeFloatLE(value);
  return [...bytes];
}
function u32(value: number): number[] {
  const bytes = Buffer.alloc(4);
  bytes.writeUInt32LE(value);
  return [...bytes];
}

export function normalizeNameplateOptions(monsterRange?: number): {
  playerRange: number;
  monsterRange: number;
} {
  const value = monsterRange ?? NAMEPLATE_MONSTER_RANGE_MIN;
  if (!Number.isFinite(value) || value <= 0)
    throw new Error("monster_range must be a positive finite number");
  return {
    playerRange: FIXED_PLAYER_NAMEPLATE_RANGE,
    monsterRange: Math.min(
      NAMEPLATE_MONSTER_RANGE_MAX,
      Math.max(NAMEPLATE_MONSTER_RANGE_MIN, value),
    ),
  };
}

export function buildNameplatePatchPlan(monsterRange?: number): {
  hookAddress: number;
  caveAddress: number;
  writes: { address: number; bytes: Uint8Array }[];
} {
  const options = normalizeNameplateOptions(monsterRange);
  const hook = Uint8Array.from([
    ...jump(0xe9, HOOK_VA, CAVE_VA),
    ...Array(26).fill(0x90),
  ]);
  const code = [
    0x8b,
    0x45,
    0x08,
    0xf6,
    0x40,
    0x28,
    0x04,
    0x75,
    0x0b,
    0xd9,
    0x45,
    0x28,
    0xd8,
    0x0d,
    ...u32(PLAYER_CONST_VA),
    0xeb,
    0x06,
    0xd9,
    0x05,
    ...u32(MONSTER_CONST_VA),
    0x51,
    0x51,
    0xd9,
    0x5c,
    0x24,
    0x04,
    0xd9,
    0x05,
    0x84,
    0x76,
    0x96,
    0x00,
    0xd9,
    0x1c,
    0x24,
    0x6a,
    0x00,
  ];
  code.push(...jump(0xe8, CAVE_VA + code.length, CALL_TARGET_VA));
  code.push(...jump(0xe9, CAVE_VA + code.length, RETURN_VA));
  const cave = Uint8Array.from(Array(0x50).fill(0xcc));
  cave.set(code);
  cave.set(f32(options.playerRange), PLAYER_CONST_VA - CAVE_VA);
  cave.set(f32(options.monsterRange), MONSTER_CONST_VA - CAVE_VA);
  return {
    hookAddress: HOOK_VA,
    caveAddress: CAVE_VA,
    writes: [
      { address: CAVE_VA, bytes: cave },
      { address: HOOK_VA, bytes: hook },
    ],
  };
}

export function shouldApplyNameplateForClientState(
  clientState: number,
): boolean {
  return clientState === 2 || clientState === 3;
}
