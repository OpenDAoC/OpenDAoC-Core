# BT Launcher Rules

## BTUI Visual Direction

- Use `Craft` and `Map` as the primary visual references for BTUI work.
- Default BTUI surfaces to silver, grey, charcoal, black, and other muted neutral tones.
- Avoid gold, bronze, copper, amber-heavy, or "fantasy parchment" treatments as the dominant palette.
- Small accent color is allowed for status and meaning:
  - badges
  - progress states
  - warnings
  - success/error feedback
  - small highlights or selection indicators
- Accent color should stay restrained. The base shell and primary panels should still read as greyscale first.

## BTUI Styling Rules

- Prefer Tailwind utility classes in `.tsx` files whenever practical.
- Do not add new standalone `.css` files for BTUI components unless Tailwind cannot reasonably express the requirement.
- Before adding or extending shared CSS, first check whether the same result can be achieved with Tailwind classes or an existing shared BTUI component.
- If shared styling is needed across multiple BTUI screens, prefer:
  1. a reusable React component
  2. a small shared helper/class pattern already in the repo
  3. shared CSS only as a last resort

## Shell And Layout

- Keep using fixed-size BTUI layouts and existing `BTUIWindow` patterns.
- Match the framed in-game feel established by the `Craft` and `Map` windows.
- Favor darker neutral panels with crisp borders over warm decorative gradients.
- Use color to support readability and state, not to paint the whole window.

## When In Doubt

- If a BTUI screen would look at home beside `Craft` and `Map`, the direction is probably right.
- If it starts looking gold-forward, bronze-forward, or like a different game's UI, pull it back toward silver/grey neutrals.
