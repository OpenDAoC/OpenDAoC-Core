# LFG Window Redesign

## Goals

- Move the LFG window onto the `bg_craft_enhance` surface and resize it to `850x580`.
- Use the wider layout to reduce mode switching and make group discovery faster.
- Keep all existing LFG backend workflows intact while improving clarity around browsing, creating, and managing groups.

## Implemented Changes

- Window shell
  - Swapped the container background from `bg_61p` to `bg_craft_enhance`.
  - Changed the BTUI window size to `850x580`.
  - Updated the inner content region to a fixed `850x546` panel so the footer tab strip still fits cleanly.

- Search and browse flow
  - Reframed the search experience as a split layout: posting list on the left, selected posting details on the right.
  - Added clearer top-level stats and action placement so refresh/create are visible immediately.
  - Added stronger card, chip, tab, and empty-state styling for better scanning.

- Posting details
  - Expanded the selected posting area into a richer overview with better emphasis on leader, activity, size, role demand, timing, and application state.
  - Kept owner actions together so transfer, edit, member management, and applicant review are easier to find.

- Group page
  - Restyled `My Group` and open group discovery cards to match the new window language.
  - Simplified the callback contract so selecting a group consistently routes back to the main detail view.

- Create/edit form
  - Reworked the form into a denser two-column layout suited to the new window width.
  - Added a small live summary card so the user can see posting intent and slot count while editing.
  - Improved spacing, field grouping, and role-selection affordance.

## UX Principles

- One glance should answer what groups exist, which one is selected, what roles are needed, and what the next action is.
- Primary actions should stay near the relevant content rather than hiding at the very bottom.
- Ownership states should feel meaningfully different from applicant states.
- Empty states should still guide the user toward creating or selecting a group.

## Follow-Up Ideas

- Add explicit sort options such as `Soonest`, `Most slots open`, and `Newest`.
- Add role filters for `Heals`, `Tank`, `Caster`, and `Stealth`.
- Surface online/offline state and expiration more aggressively in list cards.
- Add optimistic UI feedback or toast messaging for accept, reject, and withdraw actions.
