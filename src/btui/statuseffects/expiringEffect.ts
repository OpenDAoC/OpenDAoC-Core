/**
 * How an effect about to run out is called out on the icon.
 *
 * The animation is a named choice rather than a hard-coded class so a later
 * setting can offer others — a pulse, a flashing border — without the window
 * having to learn about any of them: it asks for the class and draws it.
 */
export type ExpiringEffectAnimation = "blink" | "none";

/** Seconds left at which the icon starts calling attention to itself. */
export const EXPIRING_SOON_SECONDS = 9;

export const DEFAULT_EXPIRING_EFFECT_ANIMATION: ExpiringEffectAnimation =
  "blink";

const ANIMATION_CLASS: Record<ExpiringEffectAnimation, string> = {
  blink: "btui-effect-blink",
  none: "",
};

/** A permanent effect and one that has already run out are both `false`: there
 *  is nothing to count down to in either case. */
export const isExpiringSoon = (seconds: number | null) =>
  seconds != null && seconds > 0 && seconds <= EXPIRING_SOON_SECONDS;

export const expiringAnimationClass = (
  animation: ExpiringEffectAnimation = DEFAULT_EXPIRING_EFFECT_ANIMATION,
) => ANIMATION_CLASS[animation] ?? "";
