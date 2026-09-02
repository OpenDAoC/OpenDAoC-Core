import { useCallback, useEffect, useRef, useState } from "react";

import { isBTUIRuntime, isCefInGame, isTauri } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { useCharacterChange } from "../hooks/useCharacterChange";
import {
  canCancelStatusEffect,
  cancelStatusEffect,
  getStatusEffects,
  type StatusEffect,
  type StatusEffectsSnapshot,
} from "../api/statusEffects";
import { seJson, seLog } from "./log";
import {
  isLeaderPresent,
  onSharedStatusEffects,
  publishStatusEffectsSnapshot,
  readSharedStatusEffects,
  startLeaderHeartbeat,
} from "./sharedSnapshot";

/** How often the displayed countdown is recomputed. Deadlines are absolute, so
 *  this only controls how promptly a second ticks over, never accuracy. */
const TICK_MS = 500;

/** How long the follower gives a leader that it knows is open. Only reached
 *  when the leader's own fetch never lands, so it can afford to be patient. */
const FOLLOWER_FALLBACK_MS = 5000;

/** Slack for taking a snapshot the leader published moments before the follower
 *  got round to looking — the two windows react a few milliseconds apart. */
const LEADER_SKEW_MS = 2000;

/** How long a follower waits before concluding no leader is open. Covers the
 *  cross-webview lag on a cold start, where both windows mount together. */
const LEADER_PROBE_MS = 400;

/** How long a delta is remembered so an in-flight fetch can replay it. Only has
 *  to outlast a request, with room to spare for a slow one. */
const DELTA_MEMORY_MS = 60000;

/** How many pushes may be dropped as already-covered before we conclude the
 *  server is counting from somewhere new rather than delivering out of order. */
const STALE_DROP_LIMIT = 3;

/** Enough of a spread — long, short, permanent, immune, both polarities, and
 *  one ability that has to be resolved by icon rather than tooltip id — to lay
 *  the windows out in a browser without a game client attached. */
const MOCK_SNAPSHOT: StatusEffectsSnapshot = {
  seq: 1,
  effects: [
    {
      Id: 1,
      Icon: 5441,
      Kind: "spell",
      Secs: 1800,
      Imm: false,
      Pos: true,
      Tip: 5441,
      Name: "Vigor of the Champion",
    },
    {
      Id: 2,
      Icon: 15043,
      Kind: "spell",
      Secs: 47,
      Imm: false,
      Pos: true,
      Tip: 15043,
      Name: "Weak Elixir of Speed",
    },
    {
      Id: 3,
      Icon: 480,
      Kind: "icon",
      Secs: 0,
      Imm: false,
      Pos: true,
      Tip: 0,
      Name: "Stag 3",
    },
    {
      Id: 4,
      Icon: 3480,
      Kind: "spell",
      Secs: 9,
      Imm: false,
      Pos: false,
      Tip: 3480,
      Name: "Mold Cloud",
    },
    {
      Id: 5,
      Icon: 4671,
      Kind: "spell",
      Secs: 62,
      Imm: true,
      Pos: false,
      Tip: 4671,
      Name: "Enfeeble Mind",
    },
  ],
};

const canUseMockData = () => {
  // `mock=0` forces the real endpoint, which is what makes the fetch path
  // testable in a browser where the dev default would otherwise mock it out.
  const mock = new URLSearchParams(window.location.search).get("mock");
  if (mock === "0") return false;
  // Any launcher host — Electron or the in-game CEF surface — has a real game
  // behind it, so it always gets real data. An in-game surface has no
  // `window.blackthorn`, so gating on `isTauri` alone left it on the mock
  // snapshot whenever it was served by the dev build.
  return mock === "1" || (!isBTUIRuntime && import.meta.env.DEV);
};

export interface TrackedStatusEffect extends StatusEffect {
  /** Wall-clock deadline, or null for an effect the server gave no duration. */
  expiresAt: number | null;
}

export const secondsRemaining = (effect: TrackedStatusEffect, now: number) =>
  effect.expiresAt == null
    ? null
    : Math.max(0, Math.ceil((effect.expiresAt - now) / 1000));

const readSeq = (payload: any): number | null => {
  const raw = payload?.Seq ?? payload?.seq;
  return typeof raw === "number" && Number.isFinite(raw) ? raw : null;
};

/**
 * The two sources disagree on casing: the hub pushes send `Id`/`Icon`/`Pos`,
 * while the REST endpoint serialises camelCase (`id`/`icon`/`pos`). Both are
 * read here so the rest of the hook can work in one shape.
 *
 * Reading only one casing is silent rather than loud — every field comes back
 * `undefined`, so effects collapse onto a single `undefined` id and a buff with
 * no `Pos` looks like a debuff — so anything without a usable id is dropped
 * outright instead of being carried as a blank.
 */
const readEffect = (raw: any): StatusEffect | null => {
  const id = raw?.Id ?? raw?.id;
  if (typeof id !== "number" || !Number.isFinite(id)) {
    console.warn("[StatusEffect] Ignoring effect with no usable id", raw);
    return null;
  }

  // A server too old to send a kind would have every icon read as a spell id,
  // which is what it used to mean, so that is what an absent kind falls back to.
  const kind = raw?.Kind ?? raw?.kind;

  return {
    Id: id,
    Icon: Number(raw?.Icon ?? raw?.icon ?? 0),
    Kind: kind === "icon" ? "icon" : "spell",
    Secs: Number(raw?.Secs ?? raw?.secs ?? 0),
    Imm: Boolean(raw?.Imm ?? raw?.imm),
    Pos: Boolean(raw?.Pos ?? raw?.pos),
    Tip: Number(raw?.Tip ?? raw?.tip ?? 0),
    Name: String(raw?.Name ?? raw?.name ?? ""),
  };
};

const readEffects = (value: unknown): StatusEffect[] =>
  Array.isArray(value)
    ? value
        .map(readEffect)
        .filter((effect): effect is StatusEffect => effect !== null)
    : [];

const readIds = (value: unknown): number[] =>
  Array.isArray(value) ? value.map(Number).filter(Number.isFinite) : [];

// The server does not re-push for the passage of time, so a duration is turned
// into a deadline once, on arrival, and counted down locally from there.
const track = (
  effect: StatusEffect,
  receivedAt: number,
): TrackedStatusEffect => ({
  ...effect,
  expiresAt: effect.Secs > 0 ? receivedAt + effect.Secs * 1000 : null,
});

// Effects the player already has keep the slot they are drawn in, so a snapshot
// that arrives mid-fight doesn't shuffle every icon out from under the cursor.
const replaceAll = (
  current: TrackedStatusEffect[],
  incoming: StatusEffect[],
  receivedAt: number,
): TrackedStatusEffect[] => {
  const byId = new Map<number, StatusEffect>();
  for (const effect of incoming) byId.set(effect.Id, effect);

  const next: TrackedStatusEffect[] = [];
  for (const existing of current) {
    const fresh = byId.get(existing.Id);
    if (!fresh) continue;
    byId.delete(existing.Id);
    next.push(track(fresh, receivedAt));
  }
  for (const fresh of byId.values()) next.push(track(fresh, receivedAt));

  return next;
};

type EffectDelta = {
  added: StatusEffect[];
  updated: StatusEffect[];
  removed: number[];
};

const applyDelta = (
  current: TrackedStatusEffect[],
  delta: EffectDelta,
  receivedAt: number,
): TrackedStatusEffect[] => {
  const removed = new Set(delta.removed);
  const updated = new Map(delta.updated.map((effect) => [effect.Id, effect]));

  const next: TrackedStatusEffect[] = [];
  const present = new Set<number>();
  for (const effect of current) {
    if (removed.has(effect.Id)) continue;
    const fresh = updated.get(effect.Id);
    next.push(fresh ? track(fresh, receivedAt) : effect);
    present.add(effect.Id);
  }

  // An Updated id we have never drawn is an effect we somehow missed the Added
  // for; take it rather than dropping it on the floor.
  for (const effect of [...delta.updated, ...delta.added]) {
    if (removed.has(effect.Id) || present.has(effect.Id)) continue;
    present.add(effect.Id);
    next.push(track(effect, receivedAt));
  }

  return next;
};

/**
 * Every status effect on the player, kept live off the two hub pushes and
 * counted down locally.
 *
 * Both effect windows run this independently — each is its own webview, so
 * neither can see the other's state — and each filters the list by `Pos`. They
 * see the same pushes, so the only thing worth sharing is the fetch, and
 * `polarity` decides which of the two makes it.
 */
export function useStatusEffects(polarity: "positive" | "negative") {
  // An arbitrary but stable choice, so the two windows never race for it.
  const isFollower = polarity === "negative";
  const [effects, setEffects] = useState<TrackedStatusEffect[]>([]);
  const [now, setNow] = useState(() => Date.now());
  // Deliberately a ref: the sequence number gates messages but never changes
  // what is drawn, so it must not re-render or go stale inside a listener.
  const seqRef = useRef<number | null>(null);
  const refreshingRef = useRef(false);
  const adoptedAtRef = useRef(0);
  const fallbackTimerRef = useRef(0);
  const staleDropsRef = useRef(0);
  // Deltas are kept briefly so a fetch that was in flight while they arrived can
  // put them back on top of the list it returns, instead of undoing them.
  const recentDeltasRef = useRef<Array<{ at: number; delta: EffectDelta }>>([]);
  // When a full list push last replaced everything.
  const supersededAtRef = useRef(0);
  // Effects with a cancel in flight, so holding shift and clicking twice while
  // the server is still answering doesn't send the same request again.
  const cancellingRef = useRef(new Set<number>());

  /** Take a fetched list as the new truth, whether this window asked for it or
   *  the other one shared it. */
  const adoptSnapshot = useCallback(
    (snapshot: StatusEffectsSnapshot | null, issuedAt: number) => {
      const seq = readSeq(snapshot);
      const incoming = readEffects(
        (snapshot as any)?.effects ?? (snapshot as any)?.Effects,
      );
      adoptedAtRef.current = Date.now();

      seLog(polarity, "adoptSnapshot: raw snapshot", seJson(snapshot));
      seLog(polarity, "adoptSnapshot: parsed", {
        seq,
        parsedCount: incoming.length,
        issuedAt,
        supersededAt: supersededAtRef.current,
        rememberedDeltas: recentDeltasRef.current.length,
      });

      // A fetch answers for the moment it was served, but the stream carries on
      // while it is in flight — and on login it is issued before the effects it
      // is meant to return even exist. So the two have to be reconciled, not
      // chosen between: discarding the fetch loses the effects only it knows
      // about, and applying it blindly undoes everything since.
      //
      // Which is older is decided on timing, never on sequence numbers: the
      // endpoint numbers itself independently of the pushes — it can answer
      // `seq: 1` while the stream is already at 5 — so comparing the two would
      // throw away a perfectly good list.

      // A full list push replaced everything after this fetch was asked for, so
      // there is nothing here it doesn't already account for.
      if (supersededAtRef.current > issuedAt) {
        seLog(polarity, "adoptSnapshot: DISCARDED, superseded by a full push", {
          seq,
          count: incoming.length,
          supersededAt: supersededAtRef.current,
          issuedAt,
        });
        return;
      }

      // Anything that landed mid-flight is newer than the list, so it goes back
      // on top of it rather than being lost to it.
      const replay = recentDeltasRef.current.filter(
        (entry) => entry.at > issuedAt,
      );
      seLog(polarity, "adoptSnapshot: APPLYING", {
        seq,
        count: incoming.length,
        replayingDeltas: replay.length,
      });

      // Only ever a seed. Once pushes are flowing they own the counter, because
      // it is theirs — adopting the endpoint's number would strand the gate.
      if (seq != null && seqRef.current == null) {
        seqRef.current = seq;
      }

      setEffects((current) => {
        let next = replaceAll(current, incoming, adoptedAtRef.current);
        for (const entry of replay) {
          next = applyDelta(next, entry.delta, entry.at);
        }
        seLog(polarity, "adoptSnapshot: result", {
          before: current.length,
          after: next.length,
        });
        return next;
      });
    },
    [polarity],
  );

  const fetchNow = useCallback(async () => {
    const issuedAt = Date.now();
    seLog(polarity, "GET /status-effects: issuing", { issuedAt });
    try {
      const snapshot = await getStatusEffects();
      seLog(polarity, "GET /status-effects: responded", {
        tookMs: Date.now() - issuedAt,
      });
      publishStatusEffectsSnapshot(snapshot);
      adoptSnapshot(snapshot, issuedAt);
    } catch (error) {
      seLog(polarity, "GET /status-effects: FAILED", String(error));
      throw error;
    }
  }, [adoptSnapshot, polarity]);

  /**
   * Ask the server to drop one effect the player is carrying.
   *
   * Nothing is removed here. A cancel the server accepts is followed by the
   * same `StatusEffectsChanged` push as an effect expiring, so the stream stays
   * the only thing that decides what the player has — and one that it refuses
   * leaves the grid already correct.
   */
  const cancelEffect = useCallback(
    async (effect: StatusEffect) => {
      if (!canCancelStatusEffect(effect)) {
        seLog(polarity, "cancel: REFUSED, effect cannot be cancelled", {
          Id: effect.Id,
          Name: effect.Name,
          Pos: effect.Pos,
          Imm: effect.Imm,
        });
        return;
      }

      if (cancellingRef.current.has(effect.Id)) {
        seLog(polarity, "cancel: SKIPPED, a cancel is already in flight", {
          Id: effect.Id,
        });
        return;
      }
      cancellingRef.current.add(effect.Id);

      seLog(polarity, "POST /cancel-status-effect: issuing", {
        Id: effect.Id,
        Name: effect.Name,
      });

      try {
        const response = await cancelStatusEffect(effect.Id);
        seLog(
          polarity,
          response?.success
            ? "POST /cancel-status-effect: cancelled"
            : "POST /cancel-status-effect: REFUSED by the server",
          { Id: effect.Id, error: response?.error ?? null },
        );
      } catch (error) {
        seLog(polarity, "POST /cancel-status-effect: FAILED", String(error));
      } finally {
        cancellingRef.current.delete(effect.Id);
      }
    },
    [polarity],
  );

  /** Safety net for the follower: if the leader was open but never delivered —
   *  it closed mid-request, or its fetch failed — ask for the list ourselves
   *  rather than sitting on whatever the pushes happen to carry. */
  const scheduleFollowerFallback = useCallback(
    (triggeredAt: number) => {
      window.clearTimeout(fallbackTimerRef.current);
      fallbackTimerRef.current = window.setTimeout(() => {
        if (adoptedAtRef.current >= triggeredAt) return;

        seLog(polarity, "fallback: nothing arrived from the leader; fetching");
        void fetchNow().catch((error) =>
          seLog(polarity, "fallback: fetch failed", String(error)),
        );
      }, FOLLOWER_FALLBACK_MS);
    },
    [fetchNow, polarity],
  );

  /**
   * Pull the authoritative list. This runs only on the deliberate triggers —
   * login, character switch, window open — never off the back of a push.
   *
   * Both windows react to those triggers together, so the follower defers to
   * the leader rather than asking for the same list twice.
   */
  const refresh = useCallback(
    async (options?: {
      reset?: boolean;
      trigger?: string;
      /** Set when both windows received this trigger, so the follower can wait
       *  for the leader's fetch instead of making its own. */
      shared?: boolean;
    }) => {
      seLog(polarity, `refresh: called (${options?.trigger ?? "unknown"})`, {
        reset: options?.reset ?? false,
        alreadyInFlight: refreshingRef.current,
        knownSeq: seqRef.current,
      });

      // A character change restarts the server's numbering, so the caller has to
      // be able to drop what we know rather than compare against it.
      if (options?.reset) {
        seqRef.current = null;
        staleDropsRef.current = 0;
      }

      if (refreshingRef.current) {
        seLog(polarity, "refresh: SKIPPED, a fetch is already in flight");
        return;
      }
      refreshingRef.current = true;

      const triggeredAt = Date.now();

      try {
        if (canUseMockData()) {
          seLog(polarity, "refresh: using mock data");
          adoptSnapshot(MOCK_SNAPSHOT, triggeredAt);
          return;
        }

        // A list the other window fetched moments ago answers this trigger too,
        // whatever caused it.
        const shared = readSharedStatusEffects(triggeredAt - LEADER_SKEW_MS);
        if (shared) {
          seLog(polarity, "refresh: using the other window's fetch", {
            publishedAt: shared.at,
          });
          adoptSnapshot(shared.snapshot, shared.at);
          return;
        }

        // Only a trigger both windows received is worth waiting on, because only
        // then is the leader answering the same thing right now. A window being
        // opened is nobody else's business, so waiting on it would just stall
        // this window behind a fetch that is never coming.
        if (isFollower && options?.shared) {
          // On a cold start both windows mount at once and the leader's first
          // heartbeat has not crossed between webviews yet, so an absent leader
          // is confirmed rather than assumed.
          let hasLeader = isLeaderPresent();
          if (!hasLeader) {
            await new Promise((resolve) =>
              window.setTimeout(resolve, LEADER_PROBE_MS),
            );
            hasLeader = isLeaderPresent();
          }
          seLog(polarity, "refresh: leader check", { hasLeader });

          if (hasLeader) {
            seLog(polarity, "refresh: DEFERRING to the other window");
            scheduleFollowerFallback(triggeredAt);
            return;
          }
        }

        await fetchNow();
      } catch (error) {
        seLog(polarity, "refresh: FAILED", String(error));
      } finally {
        refreshingRef.current = false;
      }
    },
    [adoptSnapshot, fetchNow, isFollower, polarity, scheduleFollowerFallback],
  );

  useEffect(
    () => onSharedStatusEffects((snapshot, at) => adoptSnapshot(snapshot, at)),
    [adoptSnapshot],
  );

  // Said continuously, not at trigger time, so the follower always knows in
  // advance whether anyone is going to answer a trigger on its behalf.
  useEffect(
    () => (isFollower ? undefined : startLeaderHeartbeat()),
    [isFollower],
  );

  useEffect(() => () => window.clearTimeout(fallbackTimerRef.current), []);

  /**
   * Order the inbound pushes. Sends go out via Task.Run, so two rapid publishes
   * can arrive out of order; anything the stream has already moved past is
   * dropped so a late arrival cannot undo newer state.
   *
   * A forward jump is *not* treated as a missed message. The sequence numbers
   * this client sees do not advance strictly one at a time, so resyncing on a
   * jump would mean fetching the whole list every time an effect landed or
   * expired — exactly what the deltas exist to avoid. Partial changes are
   * applied from the push alone; the full `StatusEffectsUpdated` list is the
   * server's own way of putting the client straight, and costs no request.
   */
  const gateDelta = useCallback(
    (payload: any): "apply" | "drop" => {
      const seq = readSeq(payload);
      if (seq == null) {
        // Unsequenced, so it can't be placed in the run, but dropping it would
        // lose real effect state. Take it and leave the counter alone.
        seLog(polarity, "gate: no sequence number, applying anyway");
        return "apply";
      }

      const known = seqRef.current;
      if (known != null && seq <= known) {
        staleDropsRef.current += 1;

        // A handful in a row is no longer a late publish overtaking a newer one —
        // the server is numbering from somewhere we can't see, which is what a
        // restarted counter looks like. Re-base rather than ignore the player's
        // effects indefinitely.
        if (staleDropsRef.current <= STALE_DROP_LIMIT) {
          seLog(polarity, "gate: DROPPED as already-covered", {
            seq,
            known,
            consecutiveDrops: staleDropsRef.current,
          });
          return "drop";
        }

        seLog(polarity, "gate: sequence restarted, re-basing", { seq, known });
      }

      seLog(polarity, "gate: accepted", { seq, previous: known });
      staleDropsRef.current = 0;
      seqRef.current = seq;
      return "apply";
    },
    [polarity],
  );

  // The full list is the server's own resync, so it is never gated: it replaces
  // everything, which cannot corrupt state whenever it arrives, and it re-bases
  // the counter — including backwards. That last part is what a character switch
  // looks like from here, since the new character's numbering starts over well
  // below the one we were just following.
  useListen("statuseffectsupdated", (event: any) => {
    seLog(polarity, "StatusEffectsUpdated: RAW EVENT", seJson(event));
    const payload = event?.payload;
    const incoming = readEffects(payload?.Effects ?? payload?.effects);
    const seq = readSeq(payload);
    seLog(polarity, "StatusEffectsUpdated: parsed", {
      seq,
      parsedCount: incoming.length,
      payloadKeys: payload ? Object.keys(payload) : null,
      firstEffect: incoming[0] ? seJson(incoming[0]) : null,
    });

    if (seq != null) seqRef.current = seq;
    staleDropsRef.current = 0;

    const receivedAt = Date.now();
    supersededAtRef.current = receivedAt;
    recentDeltasRef.current = [];

    setEffects((current) => {
      const next = replaceAll(current, incoming, receivedAt);
      seLog(polarity, "StatusEffectsUpdated: result", {
        before: current.length,
        after: next.length,
      });
      return next;
    });
  });

  useListen("statuseffectschanged", (event: any) => {
    seLog(polarity, "StatusEffectsChanged: RAW EVENT", seJson(event));
    const payload = event?.payload;
    if (gateDelta(payload) === "drop") return;

    const receivedAt = Date.now();
    const delta: EffectDelta = {
      added: readEffects(payload?.Added ?? payload?.added),
      updated: readEffects(payload?.Updated ?? payload?.updated),
      removed: readIds(payload?.Removed ?? payload?.removed),
    };

    // Remembered so a fetch still in flight can replay it afterwards.
    const cutoff = receivedAt - DELTA_MEMORY_MS;
    recentDeltasRef.current = [
      ...recentDeltasRef.current.filter((entry) => entry.at >= cutoff),
      { at: receivedAt, delta },
    ];

    seLog(polarity, "StatusEffectsChanged: parsed", {
      added: delta.added.length,
      updated: delta.updated.length,
      removed: delta.removed.length,
    });

    setEffects((current) => {
      const next = applyDelta(current, delta, receivedAt);
      seLog(polarity, "StatusEffectsChanged: result", {
        before: current.length,
        after: next.length,
      });
      return next;
    });
  });

  // Everything the flow depends on, stated once at mount so a log can be read
  // without having to guess the environment it came from.
  useEffect(() => {
    seLog(polarity, "hook mounted", {
      polarity,
      isFollower,
      isTauri,
      isCefInGame,
      usingMockData: canUseMockData(),
      path: window.location.pathname + window.location.search,
    });
  }, [isFollower, polarity]);

  useEffect(() => {
    void refresh({ reset: true, trigger: "window mounted" });
  }, [refresh]);

  // What the hook actually holds, after every change from any source.
  useEffect(() => {
    seLog(polarity, "STATE NOW", {
      total: effects.length,
      positive: effects.filter((effect) => effect.Pos).length,
      negative: effects.filter((effect) => !effect.Pos).length,
      effects: effects.map((effect) => ({
        Id: effect.Id,
        Name: effect.Name,
        Pos: effect.Pos,
        Icon: effect.Icon,
        expiresAt: effect.expiresAt,
      })),
    });
  }, [effects, polarity]);

  // Logging in on another character gives us a different player's effects and a
  // sequence counter that has started over.
  useCharacterChange(() => {
    seLog(polarity, "character change (clientstateupdate 4): clearing state");
    setEffects([]);
    void refresh({ reset: true, trigger: "character change", shared: true });
  });

  // Re-showing a hidden window doesn't remount it, and nothing was counted down
  // while the launcher was closed, so the list is refetched on the way back up.
  useListen("force_show", (event: any) => {
    if (event?.payload?.url !== window.location.pathname) {
      seLog(polarity, "force_show for another window, ignored", {
        url: event?.payload?.url,
        mine: window.location.pathname,
      });
      return;
    }

    seLog(polarity, "force_show: window re-shown");
    void refresh({ reset: true, trigger: "window shown" });
  });

  useEffect(() => {
    if (effects.length === 0) return;

    const timer = window.setInterval(() => setNow(Date.now()), TICK_MS);
    return () => window.clearInterval(timer);
  }, [effects.length]);

  return { effects, now, refresh, cancelEffect };
}
