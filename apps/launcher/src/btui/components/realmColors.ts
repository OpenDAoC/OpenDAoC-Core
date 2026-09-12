/**
 * The three realm colours, pulled from the main body colour of each realm's
 * icon (albion_cup, midgard_hammer, hibernia_tree). Anything that tints by
 * realm reads from here so the realms look the same from window to window.
 *
 * The border classes are marked important because they are laid over
 * components that set a border colour of their own (and another on hover or
 * selection), and the design system joins classes rather than merging them,
 * so without it whichever rule Tailwind emitted last would win.
 */
export const REALM_BORDER_CLASS: Record<number, string> = {
  1: "!border-[#a81c24]/70",
  2: "!border-[#2f5fa4]/70",
  3: "!border-[#3c8a34]/70",
};

export const REALM_BACKGROUND_CLASS: Record<number, string> = {
  1: "bg-[#a81c24]/20",
  2: "bg-[#2f5fa4]/20",
  3: "bg-[#3c8a34]/20",
};

/** The accent gold a finished or highlighted thing wears, as the standing window draws it. */
export const GOLD_BORDER_CLASS = "!border-[#8d6821]/95";
