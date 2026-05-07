# BTUI Shell Plan

## Goal

Standardize the outer shell of BTUI windows so they all feel like part of the same Blackthorn UI family.

For now, this plan is only about the shell:

- outer frame
- window size contract
- background treatment
- drag region
- close region
- content inset
- shell-level spacing and chrome

Everything inside the shell can stay window-specific for now.

## Reference

`BTMap` and `Craft` should be the reference BTUI family.

Why:

- it already uses the strongest framed look in BTUI
- it feels closest to the theme we want everywhere else
- it has clear shell structure instead of ad hoc page wrapping
- it already solves the important shell problems: fixed size, framed background, drag zone, close zone, and content inset
- `Craft` also establishes the right interior tone: silver/grey, darker neutrals first, with accent color used sparingly

Reference files:

- [BTMap window shell](D:/Projects/blackthorn/bt-launcher/src/btui/map/index.tsx:807)
- [Craft window](D:/Projects/blackthorn/bt-launcher/src/btui/craft/index.tsx:1)
- [BTUIWindow base wrapper](D:/Projects/blackthorn/bt-launcher/src/btui/components/BTUIWindow.tsx:1)

## Visual Rules

BTUI windows should share one visual language:

- silver, grey, charcoal, and black should be the dominant palette
- the UI should read like `Craft` and `Map`, not a gold/bronze fantasy UI
- small accents are fine for badges, status, warnings, and selection states
- accent colors should stay secondary to the neutral shell and panel treatment

## Styling Rules

- Prefer Tailwind utility classes in component files whenever possible
- Avoid introducing new BTUI `.css` files unless Tailwind cannot express the requirement cleanly
- Prefer reusable components and existing shared patterns before adding new shared CSS

## Problem

Right now BTUI windows are inconsistent at the shell level:

- some use `bg_152p`, others use `bg_craft_enhance`
- shell padding and content start positions vary
- drag and close hit areas are not standardized
- some windows look like framed in-game windows and others look like standalone pages placed inside `BTUIWindow`

That makes the whole product feel less cohesive even when individual screens are good.

## Decision

We should define one default BTUI shell and migrate windows onto it before touching interior design.

The shell standard should be:

- `BTUIWindow` remains the base wrapper
- `bg_152p` becomes the default outer shell for primary BTUI windows
- shell dimensions stay fixed and explicit per window
- drag region and close region use one shared placement pattern
- content begins inside one shared inset region

## What The Shell Includes

The shell standard should own these concerns:

- window width and height
- outer frame background
- shell root class names
- shell overlay fixes like right-edge frame compensation if needed
- drag hotspot placement
- close button hotspot placement
- content bounds and padding
- shell-safe overflow rules

The shell standard should not own these yet:

- panel styles
- buttons
- tabs
- lists
- cards
- typography tokens
- interior toolbars

## Target Shell Contract

Every major BTUI window should follow the same structure:

1. `BTUIWindow`
2. shared shell class/component
3. shell chrome
4. content inset wrapper
5. feature-specific content

In practical terms, each window should declare:

- a `SIZE` constant
- a shell variant
- its inner feature content

And should stop declaring its own shell rules inline unless there is a strong reason.

## Proposed Shared Pieces

We do not need a big system yet. We only need enough shared structure to make shell usage consistent.

Recommended additions:

- `src/btui/components/BTUIScreenShell.tsx`
- shell classes in `src/btui/shared.css`

`BTUIScreenShell` should be a thin wrapper responsible for:

- applying the outer shell class
- rendering shared drag and close hit areas
- applying the correct content inset
- supporting fixed width and height
- supporting a small number of shell variants if needed later

## Recommended Default Shell

Primary default:

- background: `bg_152p`
- shell behavior modeled after the map window
- fixed-size deterministic layout
- shared inset/padding based on the map shell

This does not mean every window must become the same size.

It does mean every window should feel like it belongs to the same frame system.

## Implementation Phases

### Phase 1: Capture The Map Shell

Extract the shell rules from `BTMap` into one reusable shell wrapper or shared class recipe.

Deliverables:

- identify the exact shell structure in `map/index.tsx`
- move shell-specific classes and positioning into a shared wrapper
- preserve the current map appearance

Success criteria:

- `BTMap` still looks the same, but its shell is no longer bespoke

### Phase 2: Define The Shell API

Create a minimal shared API for shell usage.

The API should cover:

- width
- height
- shell background / variant
- content inset
- optional shell overlays

Success criteria:

- a new BTUI window can use the shared shell without copying map chrome markup

### Phase 3: Migrate The Easiest Windows

Move a few windows with simple shell differences onto the shared shell first.

Best first candidates:

1. `lfg`
2. `guildfinder`
3. `guild`

Why these:

- they already share similar sizing
- they currently use similar `bg_craft_enhance` wrappers
- they are good tests for whether the shell can standardize without forcing interior rewrites

Success criteria:

- these windows open with the same shell language as `BTMap`
- their internal content remains mostly untouched

### Phase 4: Migrate The Rest Of The Main Windows

After the first three are stable, move the rest of the important BTUI windows over.

Suggested order:

1. `realmwar`
2. `inventory`
3. `merchant`
4. `itemdatabase`
5. `characterpage`
6. `templatebuilder`

Success criteria:

- most player-facing BTUI windows share one shell family

## Migration Rules

- shell-only changes first
- no interior redesign during shell migration unless a shell issue forces it
- keep feature behavior unchanged
- keep window sizes explicit and fixed
- avoid introducing multiple new shell variants too early
- if a window needs an exception, document it instead of improvising silently

## Open Questions To Resolve During Implementation

- whether `bg_152p` works as-is for every primary window, or whether we need one secondary shell variant later
- whether the map right-edge overlay fix should live in the shared shell or remain a map-specific exception
- what the exact standard content inset should be for shell migration
- whether some smaller windows should keep a compact shell variant

These should be answered during implementation, not before starting.

## First Milestone

The first milestone should be:

1. extract the shell from `BTMap`
2. create `BTUIScreenShell`
3. migrate `LFG`
4. migrate `Guild Finder`

If those three windows feel consistent side by side, the shell plan is working.

## Definition Of Done

This shell phase is done when:

- major BTUI windows share the same frame language
- shell markup is no longer duplicated across windows
- new windows have a clear shell recipe to follow
- interior inconsistency is no longer caused by outer window chrome drifting from screen to screen
