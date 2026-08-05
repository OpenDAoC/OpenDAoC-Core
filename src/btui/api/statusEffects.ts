import { httpGet, httpPost } from "../../http/http";

/** One live effect on the player.
 *
 *  The field names are deliberately short: the server repeats them for every
 *  effect in every push, so spelling out `SecondsRemaining` would cost a few
 *  hundred bytes of keys in a full snapshot.
 *
 *  - `Icon` / `Tip` are spell ids; `Icon` picks the sprite, `Tip` is what a
 *    delve request would be keyed by.
 *  - `Imm` is the game packet's "protected by" flag (an immunity timer or a
 *    disabled effect) rather than the effect itself being active.
 *  - `Pos` splits the list between the positive and negative windows.
 *  - `Id` is per effect *instance*, not per spell, so landing the same mez
 *    twice yields two ids. Ids survive a resync, which is what keeps icons
 *    from renumbering under the player.
 */
export interface StatusEffect {
  Id: number;
  Icon: number;
  Secs: number;
  Imm: boolean;
  Pos: boolean;
  Tip: number;
  Name: string;
}

export interface StatusEffectsSnapshot {
  success?: boolean;
  seq: number;
  effects: StatusEffect[];
}

/** The authoritative list plus the sequence number every later push counts on
 *  from. Also the recovery path whenever a sequence number doesn't line up. */
export const getStatusEffects = async (options?: {
  signal?: AbortSignal;
}): Promise<StatusEffectsSnapshot | null> =>
  await httpGet("status-effects", options);

export interface CancelStatusEffectResponse {
  success: boolean;
  error: string | null;
}

/** A debuff is not the player's to shrug off, and an `Imm` entry is a timer
 *  rather than an effect, so neither can be cancelled. The server enforces this
 *  itself; asking here keeps the request from being made at all. */
export const canCancelStatusEffect = (effect: StatusEffect) =>
  effect.Pos && !effect.Imm;

/** Drop one effect the player is carrying. Answers whether it was cancelled;
 *  the removal itself arrives over the stream like any other effect ending. */
export const cancelStatusEffect = async (
  id: number,
): Promise<CancelStatusEffectResponse | null> =>
  await httpPost("cancel-status-effect", { id });

export interface ToggleGameEffectIconsResponse {
  success: boolean;
  hidden: boolean;
}

/** Hide or restore the effect icons the game client draws itself, which these
 *  windows are there to replace. Answers with the state the server settled on. */
export const toggleGameEffectIcons = async (
  hidden: boolean,
): Promise<ToggleGameEffectIconsResponse | null> =>
  await httpPost("toggle-game-effect-icons", { hidden });
