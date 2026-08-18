# BTUI Design System

Reusable BTUI shell and neutral control primitives modeled after the current
flat BTUI window direction.

Use `BTWindowShell` for new primary BTUI windows instead of hand-writing
`BTUIWindow` frame classes:

```tsx
const SIZE = {
  Width: 850,
  Height: 580,
};

return (
  <BTWindowShell
    authStatus={authStatus}
    width={SIZE.Width}
    height={SIZE.Height}
    type={WindowType.LFG}
  >
    <FeatureWindow />
  </BTWindowShell>
);
```

Use `BTPanel`, `BTHeaderBar`, `BTHeaderTitle`, `BTHeaderButton`,
`BTIconButton`, `BTContentWell`, `BTButton`, `BTChip`, `BTText`, `BTTextField`, and
`BTTextArea` when a feature needs the same greyscale panel/control language.
Use `BTPanel variant="framed"` for filled black panes with crisp dividers. Use
`BTPanel variant="embedded"` for panes that sit inside existing client art
without adding a large filled background.

`BTText` uses a Tailwind-style `size` prop such as `text-sm`, `text-xl`, or
`text-2xl` instead of the legacy `variant` prop used by `Text`, and supports
`bold={true}` to apply the `ysabeauBold` class.

Use `BTTextButton` for text-only action buttons so they stay consistent across
windows. Give it a width per usage — nothing to size to the label, a `w-*` class
for a set width, or `fullWidth` when a row of them has to match. It renders the
label as given, and takes an optional `tooltip`:

```tsx
<BTTextButton className="w-[150px]" onClick={() => search()}>
  Search
</BTTextButton>

<BTTextButton fullWidth tooltip="Add another stat line." onClick={() => addLine()}>
  Add
</BTTextButton>
```

Height defaults to the shared 32px. Override it for a one-off with the `height`
prop (`<BTTextButton height={24}>`) — **not** a Tailwind `h-*` class.
`shared.css` is unlayered and so outranks Tailwind's `@layer utilities`, which
means `h-*` on a `.btui-button` silently does nothing; `height` sets
`--btui-button-height` inline instead, which always wins.

Use `BTIconTextButton` when the action reads better with an icon to the left of
the label — the group finder's Refresh button is the reference. It carries the
same look, width, `height`, and `tooltip` behavior as `BTTextButton` and adds an
`icon` prop that takes a react-icons element (or an image `src` string); the
icon sits before the text at the shared 14px icon size:

```tsx
<BTIconTextButton
  icon={<FaSyncAlt className={isFetching ? "animate-spin" : ""} />}
  onClick={() => void refetch()}
  tooltip="Refresh List"
>
  {isFetching ? "Refreshing" : "Refresh"}
</BTIconTextButton>
```

Controls that need the BTMap-style sharp treatment should opt in explicitly
with `surface="flat"` or `surface="embedded"` instead of relying on a parent
panel to restyle descendants.

## Window frame

New windows get the shared slim frame, not a per-window border image or filled
`bg_*` art. Wrap the window content in the `nine-slice-frame` class from
`shared.css` and turn on `showCornerIcons` on the `BTUIWindow` (or
`BTWindowShell`, which forwards it). The pattern window is the reference:

```tsx
<BTUIWindow
  width={SIZE.Width}
  height={SIZE.Height}
  type={WindowType.Patterns}
  showCornerIcons
>
  <div
    className="nine-slice-frame relative"
    style={
      {
        width: SIZE.Width,
        height: SIZE.Height,
        "--nine-slice-border": "8px",
      } as CSSProperties
    }
  >
    {/* window content */}
  </div>
</BTUIWindow>
```

`nine-slice-frame` draws `slim_window_9slice.webp` as a 9-slice on a `::before`
layer so it stretches to any size without seams, even at the fractional scale a
window is rendered at. The frame lives in the element's border, so its
`border-width` — controlled by `--nine-slice-border` — is also the content
inset; there is no separate padding to add. The default is 32px; windows whose
content should sit closer to the edge set it lower (`"--nine-slice-border":
"8px"`, as above). Don't reintroduce `bg_80p`/`bg_inv`-style frame images or a
hand-rolled `bt-border` on the outer window element — the frame is the edge.

`showCornerIcons` overlays the move / close / resize corner art
(`MoveCorner50`, `CloseCorner50`, `ScaleCorner50`) flush with the true window
corners. The icons are purely indicative (`pointer-events: none`) and sit on top
of the real drag/close/resize hit areas, and each one only appears when its
control is enabled, so it stays in sync with `showDragHandle`,
`showDefaultCloseButton`, and `showResizeHandle`. Turn it on for every primary
window so the corners read the same everywhere.

BTMap is the one exception: it keeps a dense fixed layout that already fills the
window, so it uses `btmap-nine-slice-shell` — the same frame art as an overlay
that consumes no content space — instead of `nine-slice-frame`.

## Window title

**Most windows show no title at all — that is the common case, and leaving it
off is correct.** When a window does show one, it follows a single standard: the
title is centered horizontally across the full window and styled
`ysabeauBold text-lg text-white outlineText` — Ysabeau Bold at 18px, white,
with the thin black text outline. Use the `ysabeauBold` class, **not**
`font-bold` (see [Bold](#bold) — the weight utility does not render bold here).
Item database and the bug window are the reference.

Render it as a `pointer-events-none` overlay centered over the header row rather
than as a flow element, so it stays centered on the window regardless of any
Back / close controls flanking it, and never intercepts their clicks. Give the
row no fill, no border, and no divider — a plain flex row, **not** a
`BTHeaderBar` — so the title floats on the window surface instead of sitting in a
bar or box:

```tsx
<div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
  <div className="relative z-10 flex items-center gap-2">
    {/* left-edge controls, e.g. a Back button */}
  </div>
  <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
    <div className="ysabeauBold text-lg text-white outlineText">
      Bug Reports
    </div>
  </div>
  {/* right-edge controls sit here, raised with `relative z-10` */}
</div>
```

This centered title supersedes a left-aligned `BTHeaderTitle` for the **window**
title; `BTHeaderTitle` stays for labels on interior panel headers.

## Tabs

`BTTabsN` is the standard tab control — the compact flat "tabs-n" bar craft
uses for **Craft Recipes / Craft Orders / Enhance**. Reach for it whenever a
window switches between top-level views or a panel switches between sub-views;
don't hand-roll underlined text buttons. Drive it with a `value` /
`onValueChange` pair and a `tabs` array of `{ value, label }`:

```tsx
<BTTabsN
  bare
  className="craft-top-tabs"
  value={selectedTab}
  onValueChange={(tab) => setSelectedTab(tab as CraftTab)}
  tabs={[
    { value: "CraftRecipes", label: "Craft Recipes" },
    { value: "CraftOrders", label: "Craft Orders" },
    { value: "Enhance", label: "Enhance" },
  ]}
/>
```

`bare` drops the tab-bar frame art so the tabs sit flush on the window's own
surface, which is what the craft tabs do. Omit `bare` to get the framed
`tab_bar_n` background — use that for a tab strip floating over open content
that needs its own container. Each tab also takes `icon`, `disabled`, and
`title`.

`badgeReview` and `badgeActive` put a corner dot on a tab holding something the
player has not dealt with. `badgeReview` is amber on the top-right and means a
decision is waiting — craft order bids raise it on **Templates**, then on **My
Orders** inside it. `badgeActive` is green on the top-left and means work the
player has taken on — assigned craft orders raise it on **Craft Orders**, then
on **Accepted** inside it. The corner is as load-bearing as the colour, so the
two stay on opposite sides and never stack. Both use the `.btui-badge-dot`
classes the BTUI menu buttons use; style attention markers with those rather
than a new one, and note a top-left dot will sit over a tab's `icon`.

`leadingAction` and `trailingAction` render a control at the start/end of the
bar past a flexible spacer — a **Back** button on the left, a refresh icon on
the right — the way the craft orders sub-tabs do. `fill` stretches the tabs to
share the width evenly.

Size comes from the `--btui-tabs-n-*` custom properties, so tune height and
font per window with a class rather than utilities: `craft-top-tabs` sets a
32px bar with 14px labels, `craft-order-tabs` a taller row with fixed-width
tabs. Follow that pattern for a new window's tab sizing.

`BTTabs` (the large ornate image tab bar) and `BTTabButton` / `BTTabStrip` are
the heavier, older treatments. Prefer `BTTabsN`; reach for `BTTabs` only when a
window deliberately wants that oversized masthead-style tab row.

## Text

Body text is `text-sm`, and **13px is the floor** — nothing in a BTUI window
should render smaller. Keep reforge and group finder are the reference: both
sit entirely at or above 13px.

| Size                   | Use for                                                |
| ---------------------- | ------------------------------------------------------ |
| `text-[13px]`          | Dense secondary text: tooltips, column headers, chips. |
| `text-sm`              | The default: body copy, names, list rows.              |
| `text-[15px]`          | Emphasis numbers sitting next to body text.            |
| `text-base`            | Gold section headers.                                  |
| `text-xl` / `text-2xl` | Window mastheads and hero figures.                     |

`:root` sets `font-size: 16px` (`styles.css`) and `tailwind.config.js` adds no
`fontSize` overrides, so Tailwind's scale is literal here: `text-sm` **is**
`text-[14px]`, and `text-base` is 16px. Write `text-sm` — keep reforge spells
that one size both ways, and the two are the same declaration.

Do **not** reach for `text-xs` or a smaller arbitrary value. `BTText` still
accepts `size="text-xs"` because its union mirrors Tailwind's full scale, but
12px is under the floor.

The primitives carry the floor themselves: `BTEmptyState` defaults to
`text-sm`, and `BTButton` / `BTMenuItemButton` on a `flat`, `ghost`, or
`embedded` surface default to 13px. Don't re-pin a size at the call site just
to reach the floor. Pass one only to deliberately leave the default, the way
loyalty uses `text-[16px]` for a larger empty state.

`Text`'s `variant` prop is the legacy scale and every variant is under the
floor — `body` is 12px, `value` 11px, `label` and `caption` 10px. Use `BTText`
with `size` instead.

Do **not** add letter-spacing. Text — including short gold section headers and
column labels — renders at normal tracking; drop any `tracking-*` utility you
find (keep reforge used `tracking-[0.08em]` on its headers and read too airy).
Ysabeau is already spaced for BTUI at these sizes.

## Bold

**Bold is a font swap, not a weight.** `:root` sets `font-synthesis: none`
(`styles.css`) and Ysabeau ships as two separate single-weight faces — regular
(`Ysabeau`) and bold (`YsabeauBold`). So a Tailwind weight utility like
`font-bold`, `font-semibold`, or `font-medium` on Ysabeau text has no bold face
to resolve to and the browser will not synthesize one: it renders at regular
weight and silently does nothing. Only swapping the family to the bold face
actually looks bold.

Reach for bold one of two ways, and never with a `font-*` weight utility:

| Use                     | For                                             |
| ----------------------- | ----------------------------------------------- |
| `bold` prop on `BTText` | Anything already rendered through `BTText`.     |
| `ysabeauBold` class     | Plain elements — titles, names, section labels. |

```tsx
<BTText size="text-sm" bold>{item.name}</BTText>
<div className="ysabeauBold text-base text-white outlineText">Item Database</div>
```

Do **not** add `font-bold` / `font-semibold` / `font-medium` for emphasis, and
drop them when you touch a window that still has them — they read as intent in
the markup but produce no bold on screen.

## Tooltips

Hover hints go through `BTTooltip`, **never** a native `title` attribute. A
`title` is drawn by the OS, not the page: it ignores every BTUI style, and in
the in-game CEF host it is a real window the compositor keeps on screen, which
shoves a window sitting against a screen edge inward when it appears.

Wrap the trigger — it must be a single element that can take a ref:

```tsx
<BTTooltip tooltip="Select money to trade">
  <button onClick={() => setShowMoneyPopup((open) => !open)}>
    <DAoCGold price={playerMoney} />
  </button>
</BTTooltip>
```

`placement` takes `top` (default), `bottom`, `left`, or `right`.

Every button primitive — `BTButton`, `BTIconButton`, `BTTextButton`,
`BTIconTextButton` — and `BTText` do this for you. Pass `tooltip` (and
`tooltipPlacement`) instead of wrapping them:

```tsx
<BTIconButton tooltip="Toggle Vault view" onClick={toggleVault}>
  <FaVault />
</BTIconButton>
```

They also **promote a plain `title` into the styled tooltip** and keep it off
the DOM, so an existing `title="Refresh"` renders the BTUI tooltip rather than
the OS one. `tooltip` is the prop to reach for in new code; `title` is
supported so the older call sites are right by default.

Two things the primitives handle that a hand-rolled `BTTooltip` wrapper would
miss: a string tip becomes the `aria-label` of an **icon-only** button, which
would otherwise lose its accessible name along with `title`; and a **disabled**
button gets a wrapper element, because Chromium fires no mouse events on one, so
a tooltip explaining why it is disabled would never appear.

`BTTooltip` renders no DOM of its own — it clones the child and attaches hover
handlers — so wrapping an element never changes layout. Two cases where it needs
care anyway:

- **A disabled raw control** needs its own hover target, for the reason above.
  Match the wrapper to how the control is sized: `inline-flex` for a button that
  sizes to its content, `grid` for one that stretches to a grid cell or is
  `w-full`. Skip the wrapper entirely when the control is absolutely positioned
  — the wrapper would be a zero-size box and the tooltip would anchor to the
  wrong place.
- **Tabs** cannot take a wrapper at all: `.btui-tabs-n-fill` sizes the tab as a
  flex child and the `+` rule overlaps adjacent tabs by 1px, both of which an
  extra element breaks. Disabled tabs therefore carry `aria-disabled` instead of
  `disabled`, and `shared.css` keys their styling off that attribute. Keep it
  that way if you touch those rules.

Tips are routinely computed, so `BTTooltip` treats a nullish or empty tip as "no
tooltip" rather than rendering an empty box on hover.

Rich item/effect tooltips are a different component — use `OverlayTooltip`
(`components/OverlayTooltip`), which draws into the full-screen overlay window
so the tooltip can extend past the BTUI window it was hovered in.

## Checkboxes

Use `DAoCCheckbox` (`components/DAoCCheckbox`) for every checkbox — it draws the
client-art checked/unchecked box that is the BTUI standard. Drive it with
`checked` + `onToggled`, pass the label as children, and use `disabled` to lock
it:

```tsx
<DAoCCheckbox
  checked={searchFilter.useableOnly}
  disabled={!canEdit}
  onToggled={(on) => setSearchFilter({ ...searchFilter, useableOnly: on })}
>
  <div>Only Show Useable Items</div>
</DAoCCheckbox>
```

Do **not** hand-roll a native `<input type="checkbox">` (even with
`accent-*`) — route checkboxes through `DAoCCheckbox` so they match everywhere.

## Borders

Anything drawing its own edge — rather than inheriting one from a primitive
above — should use the shared border classes from `shared.css` instead of a
per-window border. They give the square corners and neutral grey the pattern
window established, from one set of tokens:

| Class              | Use for                                          |
| ------------------ | ------------------------------------------------ |
| `bt-border`        | The default edge: panels, wells, fields, badges. |
| `bt-border-strong` | Surfaces that read as inset — slots, item wells. |
| `bt-border-b`      | Dividers under a header or between list rows.    |

These are the only rules in `shared.css` inside `@layer components`, so a
Tailwind border utility on the same element still wins — `bt-border
border-dashed` for a placeholder, or `border-cyan-200/60` for a selected row.
Retune every window at once by editing `--bt-border-color` and friends.

`goldBorder` and `rounded-*` are the old per-window treatment; craft has been
converted, and the remaining windows should follow.

## Text boxes

`bt-field` is the shared text box — the keep reforge stat assignments look (Value /
Util). Use it for every `<input>`, `BTSelect`, and read-only value box so a row
of them lines up: it carries the 38px height, the square grey edge, the dark
fill, and the 15px text. Only width belongs at the call site, and a numeric box
that has to match keep reforge's Value column takes `w-[52px]`:

```tsx
<BTInput className="bt-field w-[52px] text-center" type="number" />
<BTSelect className="bt-field px-[10px]" value={…} options={…} onChange={…} />
<div className="bt-field flex items-center justify-center">{utility}</div>
```

## Drop-downs

`BTSelect` is the drop-down, and **BTUI must never use a native `<select>`**.
In game the page is painted offscreen by CEF into the game's back buffer, and
the platform's own option popup is a separate window with no surface to appear
on. It still takes the clicks, so a native list is fully operable and completely
invisible — the worst way for a control to fail.

It takes `value` / `options` / `onChange` and stays typed on the option value,
so a numeric field hands back a number and no call site parses strings. Give
`className` whatever the field it sits beside wears — the trigger takes the
layout slot directly, so widths and grid placement carry over unchanged. The
list is anchored and portalled, which keeps it clear of the scrolling panes and
fixed-size windows these fields live in.

```tsx
<BTSelect
  ariaLabel="Stat"
  className="bt-field px-[8px]"
  value={line.property}
  options={properties.map((p) => ({ value: p.name, label: p.value }))}
  onChange={(property) => updateLine(index, { property })}
/>
```

`BTSearchField` is the shared search box — a `bt-field` with the magnifier
sitting inside it. Give the width to `containerClassName`; the input fills it.
`onSearch` fires on Enter, so pass it when the search runs on demand and omit
it when the field filters as you type:

```tsx
{
  /* Item database: runs on Enter or the Search button. */
}
<BTSearchField
  containerClassName="w-[204px]"
  placeholder="Search by name"
  value={searchFilter.searchTerm}
  onChange={(e) =>
    setSearchFilter({ ...searchFilter, searchTerm: e.target.value })
  }
  onSearch={() => search()}
/>;

{
  /* Craft: filters the recipe list as you type, so no onSearch. */
}
<BTSearchField placeholder="Search for an item" onChange={onSearchChange} />;
```

It builds on `BTInput` rather than a bare `<input>`, so focus keeps setting the
`isInInput` store flag the way every other input in BTUI does.

Do **not** reach for `lfg-field` in new code, and drop it when you touch a
window that still has it. It is unlayered, so it beats the utilities sitting
right next to it — `lfg-field rounded-none` still renders an 8px radius, and
its `bg-*`/`border-*`/`px-*` neighbours are silently dead. That is why the old
keep reforge fields needed `text-[15px]!`; `bt-field` needs no `!`.

`daocInput` / `daocInputSmall` / `daocInputSmaller` are the legacy client-art
fields (background image, fixed 44px height). Item database has been converted;
auction house still uses them.

## Toasts

Transient feedback — "Crafted X", a failed server action — goes through
`react-toastify`, and **every toast in BTUI already carries the shared style**.
A window only has to import the stock stylesheet and render a bare container:

```tsx
import "react-toastify/dist/ReactToastify.css";
import { ToastContainer, toast } from "react-toastify";

// once per window, as the last child of the window shell
<ToastContainer position="top-right" autoClose={3000} />;

// anywhere inside it
toast.error(res?.error ?? "Failed to fulfill order");
```

`shared.css` overrides react-toastify's `--toastify-*` custom properties, so the
toast picks up the BTUI surface automatically: the dark `rgba(10,10,10,0.96)`
fill and `bt-border-strong` edge every floating BTUI popup uses, square corners,
Ysabeau at `text-sm`, and a 3px left accent stripe carrying the type
(error / success / warning / info) instead of a filled coloured panel.

Do **not** restyle toasts at the call site — no `toastClassName`, no `theme`, no
per-window colour or `style={{ zIndex }}`. The z-index is already lifted above
the `z-[99990]` modals windows portal over their content, and a local override
is how the set drifts apart. `position` and `autoClose` are the two knobs worth
setting per window.

The overrides live outside `@layer components`, unlike the border and field
classes: `ReactToastify.css` is unlayered, and an unlayered rule beats a layered
one at **any** specificity, so a layered block would silently lose. They also
use a doubled `:root:root` and compound class selectors to outrank Toastify's
own `:root` and single-class rules regardless of stylesheet order, which differs
per window. Keep both properties if you retune them.

Two things to check when adding a container to a window that lacks one. It must
be inside the window shell but outside any scaled/clipped content wrapper, and
a window that calls `toast.*` without rendering a container drops every toast
silently — craft did exactly that, and its `OrderCraftModal` messages went
nowhere until the container was added.

Craft-style surfaces can also reuse `BTTabStrip`, `BTTabButton`,
`BTClientTabButton`, `BTListRow`, `BTListRowButton`, `BTItemSlot`,
`BTProgressBar`, `BTSectionLabel`, `BTMenuButton`, `BTMenuItems`,
`BTMenuItemButton`, `BTDataCard`, `BTDataCardHeader`, and `BTEmptyState`.
