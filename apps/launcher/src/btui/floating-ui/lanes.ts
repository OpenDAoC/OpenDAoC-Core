// Three lanes per direction: -1 left, 0 center, 1 right.
export type FloatingLane = -1 | 0 | 1;
export type FloatingDirection = "up" | "down";

export const CENTER_LANE: FloatingLane = 0;
export const SIDE_LANES: readonly FloatingLane[] = [-1, 1];
export const LANE_OFFSET_PX = 90;
// Random horizontal drift never exceeds this, and never lets a message leave
// its own lane band, so adjacent lanes cannot overlap however wide the text.
export const MAX_LANE_JITTER_PX = 30;
const LANE_JITTER_MARGIN_PX = 4;
// Average digit advance as a fraction of font size for the bundled fonts.
const GLYPH_WIDTH_EM = 0.6;

export function estimateTextWidthPx(
  text: string,
  fontSizePx: number,
  scale: number,
): number {
  return text.length * fontSizePx * GLYPH_WIDTH_EM * scale;
}

export function randomLaneOffsetPx(
  textWidthPx: number,
  random: () => number = Math.random,
): number {
  const room = LANE_OFFSET_PX / 2 - textWidthPx / 2 - LANE_JITTER_MARGIN_PX;
  const range = Math.min(MAX_LANE_JITTER_PX, room);
  if (range <= 0) {
    return 0;
  }
  return Math.round((random() * 2 - 1) * range);
}

export const MESSAGE_LIFETIME_MS = 1600;
export const MAX_FLOATING_UI_QUEUE_DELAY_MS = 180;
// How many staggers deep a lane may queue before it is treated as overloaded.
export const MAX_FLOATING_UI_QUEUE_STAGGERS = 3;
export const OVERLOADED_FLOATING_UI_STAGGER_MS = 50;
// How long after a weapon hit the center lane stays reserved for weapon damage.
export const WEAPON_LANE_RESERVE_MS = 3000;
// How long a lane counts as busy for non-weapon lane selection after a message
// starts there, independent of the stagger setting. Selection only; it never
// delays a message.
export const MIN_LANE_SPACING_MS = 250;

export type LanePlacementInput = {
  direction: FloatingDirection;
  // Weapon swings and their outcomes (block, parry, miss...) get first claim on
  // the center lane; everything else yields it while swings are landing.
  weaponFamily: boolean;
  // Never leaves the center lane (quest progress).
  centerOnly: boolean;
};

export type PlacedMessage = {
  direction: FloatingDirection;
  lane: FloatingLane;
  createdAt: number;
  delayMs: number;
};

export type LanePlacement = {
  lane: FloatingLane;
  delayMs: number;
  overloaded: boolean;
};

type LaneState = {
  nextFree: number;
  lastStart: number;
  lastWeaponStart: number;
};

export function laneKey(direction: FloatingDirection, lane: FloatingLane) {
  return `${direction}:${lane}`;
}

/**
 * Plans lanes and delays for one batch of messages. Construct it with the
 * messages still on screen, then call `place` once per new message in arrival
 * order; each placement updates the planner so later messages in the same
 * batch avoid the lanes already taken.
 */
export class LanePlanner {
  private readonly lanes = new Map<string, LaneState>();
  private readonly maxQueueDelayMs: number;

  constructor(
    private readonly now: number,
    private readonly staggerMs: number,
    visible: Iterable<PlacedMessage>,
    // Last weapon-family start per lane key, kept by the caller beyond message
    // removal so the reservation honors WEAPON_LANE_RESERVE_MS in full.
    private readonly weaponStarts: Map<string, number>,
    // When false every message uses the center lane and only the stagger
    // separates them, which is the pre-lane behavior.
    private readonly multiLane = true,
  ) {
    // Do not let a burst of combat events build a multi-second queue. Once a
    // lane is backed up, spill to another lane (or, failing that, show the
    // event promptly with a short spacing) instead of displaying stale damage
    // long after it happened. The cap scales with the configured stagger so a
    // normal two- or three-hit sequence is never mistaken for a burst.
    this.maxQueueDelayMs = Math.max(
      MAX_FLOATING_UI_QUEUE_DELAY_MS,
      staggerMs * MAX_FLOATING_UI_QUEUE_STAGGERS,
    );

    // A message keeps occupying its lane until its animation ends, so every
    // still-visible message (not just ones that haven't started yet) pushes the
    // lane's next free slot to at least one stagger after its start. Without
    // this, a crit that lands a beat after the base hit has already begun
    // animating gets delay 0 and stacks on top of it.
    for (const message of visible) {
      const startAt = message.createdAt + message.delayMs;
      if (startAt + MESSAGE_LIFETIME_MS <= now) {
        continue;
      }

      const lane = this.getLane(message.direction, message.lane);
      lane.nextFree = Math.max(lane.nextFree, startAt + staggerMs);
      lane.lastStart = Math.max(lane.lastStart, startAt);
    }
  }

  private getLane(direction: FloatingDirection, lane: FloatingLane) {
    const key = laneKey(direction, lane);
    let state = this.lanes.get(key);
    if (!state) {
      state = {
        nextFree: this.now,
        lastStart: -Infinity,
        lastWeaponStart: this.weaponStarts.get(key) ?? -Infinity,
      };
      this.lanes.set(key, state);
    }
    return state;
  }

  private delayFor(direction: FloatingDirection, lane: FloatingLane) {
    return Math.max(this.getLane(direction, lane).nextFree - this.now, 0);
  }

  place(message: LanePlacementInput): LanePlacement {
    const placement = this.choose(message);
    const startAt = this.now + placement.delayMs;
    const state = this.getLane(message.direction, placement.lane);
    state.nextFree =
      startAt +
      (placement.overloaded
        ? OVERLOADED_FLOATING_UI_STAGGER_MS
        : this.staggerMs);
    state.lastStart = Math.max(state.lastStart, startAt);
    if (message.weaponFamily) {
      state.lastWeaponStart = Math.max(state.lastWeaponStart, startAt);
      this.weaponStarts.set(
        laneKey(message.direction, placement.lane),
        state.lastWeaponStart,
      );
    }
    return placement;
  }

  private choose(message: LanePlacementInput): LanePlacement {
    const { direction } = message;
    const now = this.now;

    if (message.centerOnly || !this.multiLane) {
      const delayMs = this.delayFor(direction, CENTER_LANE);
      return delayMs <= this.maxQueueDelayMs
        ? { lane: CENTER_LANE, delayMs, overloaded: false }
        : { lane: CENTER_LANE, delayMs: 0, overloaded: true };
    }

    const center = this.getLane(direction, CENTER_LANE);
    // Prefer the side lane that has gone longest without a message.
    const sides = [...SIDE_LANES].sort(
      (a, b) =>
        this.getLane(direction, a).lastStart -
        this.getLane(direction, b).lastStart,
    );
    const centerReserved =
      !message.weaponFamily &&
      now - center.lastWeaponStart < WEAPON_LANE_RESERVE_MS;
    const candidates = centerReserved ? sides : [CENTER_LANE, ...sides];

    if (message.weaponFamily) {
      // Weapon hits hold the center and only spill once it is backed up.
      for (const lane of candidates) {
        const delayMs = this.delayFor(direction, lane);
        if (delayMs <= this.maxQueueDelayMs) {
          return { lane, delayMs, overloaded: false };
        }
      }
    } else {
      // Everything else takes the lane it can show in soonest, so a burst
      // (an AoE landing on several targets) fans out across the lanes
      // instead of queuing in one. Center wins ties, so a lone spell hit
      // with nothing else on screen still lands there. A lane that was just
      // used counts as busy for MIN_LANE_SPACING_MS even at stagger 0, so a
      // burst spreads rather than overlapping in one lane.
      let best: FloatingLane | null = null;
      let bestBusyUntil = Infinity;
      for (const lane of candidates) {
        const state = this.getLane(direction, lane);
        const busyUntil = Math.max(
          state.nextFree,
          state.lastStart + MIN_LANE_SPACING_MS,
        );
        if (busyUntil < bestBusyUntil) {
          best = lane;
          bestBusyUntil = busyUntil;
        }
      }
      if (best !== null) {
        const delayMs = this.delayFor(direction, best);
        if (delayMs <= this.maxQueueDelayMs) {
          return { lane: best, delayMs, overloaded: false };
        }
      }
    }

    // Every candidate is backed up: drop into whichever holds the oldest
    // message and show immediately.
    let fallback = candidates[0];
    for (const lane of candidates) {
      if (
        this.getLane(direction, lane).lastStart <
        this.getLane(direction, fallback).lastStart
      ) {
        fallback = lane;
      }
    }
    return { lane: fallback, delayMs: 0, overloaded: true };
  }
}
