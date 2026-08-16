import type {
  BtuiDisplayPreference,
  BtuiPresentationOptions,
} from "../src/models/config.ts";

export interface DisplayRectangle {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface DisplayLike {
  id: number;
  label: string;
  bounds: DisplayRectangle;
}

function finite(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value);
}

export function normalizeBtuiPresentation(
  value: unknown,
): BtuiPresentationOptions {
  const candidate =
    value && typeof value === "object"
      ? (value as Record<string, unknown>)
      : {};
  const rawDisplay =
    candidate.display && typeof candidate.display === "object"
      ? (candidate.display as Record<string, unknown>)
      : undefined;
  const rawBounds =
    rawDisplay?.bounds && typeof rawDisplay.bounds === "object"
      ? (rawDisplay.bounds as Record<string, unknown>)
      : undefined;
  const display =
    rawDisplay &&
    rawBounds &&
    finite(rawDisplay.id) &&
    finite(rawBounds.x) &&
    finite(rawBounds.y) &&
    finite(rawBounds.width) &&
    finite(rawBounds.height)
      ? {
          id: rawDisplay.id,
          ...(typeof rawDisplay.label === "string" && rawDisplay.label.trim()
            ? { label: rawDisplay.label.trim() }
            : {}),
          bounds: {
            x: rawBounds.x,
            y: rawBounds.y,
            width: rawBounds.width,
            height: rawBounds.height,
          },
        }
      : undefined;
  return {
    mode: candidate.mode === "companion" ? "companion" : "inGame",
    ...(display ? { display } : {}),
  };
}

function sameBounds(left: DisplayRectangle, right: DisplayRectangle): boolean {
  return (
    left.x === right.x &&
    left.y === right.y &&
    left.width === right.width &&
    left.height === right.height
  );
}

export function resolvePreferredDisplay<T extends DisplayLike>(
  displays: readonly T[],
  preference: BtuiDisplayPreference | undefined,
  primary: T,
): T {
  if (!preference) return primary;
  return (
    displays.find((display) => display.id === preference.id) ??
    displays.find((display) => sameBounds(display.bounds, preference.bounds)) ??
    (() => {
      const labelMatches = displays.filter(
        (display) =>
          Boolean(preference.label) && display.label === preference.label,
      );
      return labelMatches.length === 1 ? labelMatches[0] : undefined;
    })() ??
    primary
  );
}

export function displayPreference(display: DisplayLike): BtuiDisplayPreference {
  return {
    id: display.id,
    ...(display.label ? { label: display.label } : {}),
    bounds: { ...display.bounds },
  };
}

export function displayFingerprint(display: DisplayLike): string {
  const label = display.label
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/gu, "-");
  return `${display.id}-${label || "display"}@${display.bounds.width}x${display.bounds.height}`;
}

export function clampToWorkArea<T extends DisplayRectangle>(
  bounds: T,
  area: DisplayRectangle,
): DisplayRectangle {
  const width = Math.min(Math.max(1, Math.round(bounds.width)), area.width);
  const height = Math.min(Math.max(1, Math.round(bounds.height)), area.height);
  return {
    x: Math.min(
      Math.max(Math.round(bounds.x), area.x),
      area.x + area.width - width,
    ),
    y: Math.min(
      Math.max(Math.round(bounds.y), area.y),
      area.y + area.height - height,
    ),
    width,
    height,
  };
}
