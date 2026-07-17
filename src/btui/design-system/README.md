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
for a set width, or `fullWidth` when a row of them has to match. It uppercases
its own label, and takes an optional `tooltip`:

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

Controls that need the BTMap-style sharp treatment should opt in explicitly
with `surface="flat"` or `surface="embedded"` instead of relying on a parent
panel to restyle descendants.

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

`bt-field` is the shared text box — the keep reforge stat pattern look (Value /
Util). Use it for every `<input>`, `<select>`, and read-only value box so a row
of them lines up: it carries the 38px height, the square grey edge, the dark
fill, and the 15px text. Only width belongs at the call site, and a numeric box
that has to match keep reforge's Value column takes `w-[52px]`:

```tsx
<BTInput className="bt-field w-[52px] text-center" type="number" />
<select className="bt-field px-[10px]">…</select>
<div className="bt-field flex items-center justify-center">{utility}</div>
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

Craft-style surfaces can also reuse `BTTabStrip`, `BTTabButton`,
`BTClientTabButton`, `BTListRow`, `BTListRowButton`, `BTItemSlot`,
`BTProgressBar`, `BTSectionLabel`, `BTMenuButton`, `BTMenuItems`,
`BTMenuItemButton`, `BTDataCard`, `BTDataCardHeader`, and `BTEmptyState`.
