import { readFile } from "node:fs/promises";

export interface ZoneBounds {
  zoneId: number;
  offsetX: number;
  offsetY: number;
  width: number;
  height: number;
}

export class ZoneBoundsCache {
  private readonly bounds = new Map<number, ZoneBounds>();

  loadBytes(bytes: Uint8Array): void {
    this.loadText(new TextDecoder("windows-1252").decode(bytes));
  }

  async loadFile(file: string): Promise<void> {
    this.loadBytes(await readFile(file));
  }

  loadText(content: string): void {
    this.bounds.clear();
    const lines = content.split(/\r?\n/);
    for (let index = 0; index < lines.length; index++) {
      if (!/^\[region\d+\]$/i.test(lines[index].trim())) continue;
      const values = new Map<string, string>();
      while (++index < lines.length && !lines[index].trim().startsWith("[")) {
        const match =
          /^(zone\d+_(?:number|offsetx|offsety|width|height))\s*=\s*(\d+)$/i.exec(
            lines[index].trim(),
          );
        if (match) values.set(match[1].toLowerCase(), match[2]);
      }
      index--;
      const prefixes = new Set(
        [...values.keys()].map((key) => key.match(/^zone\d+_/i)![0]),
      );
      for (const prefix of prefixes) {
        const numbers = ["number", "offsetx", "offsety", "width", "height"].map(
          (key) => Number(values.get(`${prefix}${key}`)),
        );
        if (numbers.every(Number.isSafeInteger)) {
          const [zoneId, offsetX, offsetY, width, height] = numbers;
          this.bounds.set(zoneId, { zoneId, offsetX, offsetY, width, height });
        }
      }
    }
  }

  get(zoneId: number): ZoneBounds | undefined {
    const value = this.bounds.get(zoneId);
    return value && { ...value };
  }
  all(): ZoneBounds[] {
    return [...this.bounds.values()].map((value) => ({ ...value }));
  }
}
