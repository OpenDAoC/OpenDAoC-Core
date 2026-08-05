import StatusEffectsWindow from "../statuseffects/StatusEffectsWindow";

// A window of its own, rather than a pane of the negative one, purely so the
// player can park buffs and debuffs in different places on screen.
export default function PositiveEffects() {
  return <StatusEffectsWindow polarity="positive" />;
}
