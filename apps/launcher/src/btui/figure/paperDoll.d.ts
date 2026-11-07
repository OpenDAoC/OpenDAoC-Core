export interface PaperDollItem {
  slot: number;
  model: number;
  color?: number;
  extension?: number;
  emblem?: number;
}

export interface PaperDollLook {
  model: number;
  face?: number[];
  vampiir?: boolean;
  hoodUp?: boolean;
  cloakHidden?: boolean;
  helmHidden?: boolean;
  visibleWeapons?: number;
  items?: PaperDollItem[];
}

export interface PaperDoll {
  update(look: PaperDollLook | null | undefined): void;
  resize(width: number, height: number): void;
  setYaw(radians: number): void;
  show(on: boolean): void;
  dispose(): void;
}

/** The game's doll arch (data/ppdmask.tga) as a PNG data URL to use as a CSS mask, or null. */
export function dollArchMask(): Promise<string | null>;

export function createPaperDoll(
  canvas: HTMLCanvasElement,
  options?: { onStatus?: (status: string) => void },
): PaperDoll;
