import { useCallback, useEffect, useState } from "react";
import { useListen } from "./useListen";
import { invoke } from "../runtime";
import { getBTRealtimeEventName } from "../services/cefRealtimeBridge";

export interface PlayerPosition {
  heading: number | null;
  x: number | null;
  y: number | null;
  z: number | null;
}

const EMPTY_POSITION: PlayerPosition = {
  heading: null,
  x: null,
  y: null,
  z: null,
};
const CEF_POSITION_EVENT = getBTRealtimeEventName("PlayerPosition");

function normalizePosition(value: unknown): PlayerPosition {
  if (!value || typeof value !== "object") return EMPTY_POSITION;
  const candidate = value as Partial<Record<keyof PlayerPosition, unknown>>;
  if (
    typeof candidate.x !== "number" ||
    !Number.isFinite(candidate.x) ||
    typeof candidate.y !== "number" ||
    !Number.isFinite(candidate.y) ||
    typeof candidate.z !== "number" ||
    !Number.isFinite(candidate.z) ||
    typeof candidate.heading !== "number" ||
    !Number.isInteger(candidate.heading) ||
    candidate.heading < 0 ||
    candidate.heading >= 4096
  )
    return EMPTY_POSITION;
  return {
    heading: candidate.heading,
    x: candidate.x,
    y: candidate.y,
    z: candidate.z,
  };
}

/**
 * Every sample the position feed produces, handed over without any state of its
 * own. `usePlayerPosition` renders the latest one; a caller that only cares
 * whether the numbers are changing can watch them without re-rendering 10 times
 * a second.
 */
export function usePlayerPositionSamples(
  onSample: (position: PlayerPosition) => void,
): void {
  useListen("player-position", (event) =>
    onSample(normalizePosition(event.payload)),
  );
  useListen(CEF_POSITION_EVENT, (event) =>
    onSample(normalizePosition(event.payload?.Data)),
  );
}

/** Live DAoC coordinates sampled by the Electron main process at 10 Hz. */
export function usePlayerPosition(): PlayerPosition {
  const [position, setPosition] = useState<PlayerPosition>(EMPTY_POSITION);
  const adopt = useCallback((next: PlayerPosition) => {
    setPosition((previous) =>
      previous.x === next.x &&
      previous.y === next.y &&
      previous.z === next.z &&
      previous.heading === next.heading
        ? previous
        : next,
    );
  }, []);

  usePlayerPositionSamples(adopt);

  useEffect(() => {
    let cancelled = false;
    void invoke<unknown>("get_player_position")
      .then((value) => {
        if (!cancelled) adopt(normalizePosition(value));
      })
      .catch(() => {
        // Browser previews and older launchers do not expose this command.
      });
    return () => {
      cancelled = true;
    };
  }, [adopt]);

  return position;
}
