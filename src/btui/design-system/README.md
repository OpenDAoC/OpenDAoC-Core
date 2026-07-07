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

Controls that need the BTMap-style sharp treatment should opt in explicitly
with `surface="flat"` or `surface="embedded"` instead of relying on a parent
panel to restyle descendants.

Craft-style surfaces can also reuse `BTTabStrip`, `BTTabButton`,
`BTClientTabButton`, `BTListRow`, `BTListRowButton`, `BTItemSlot`,
`BTProgressBar`, `BTSectionLabel`, `BTMenuButton`, `BTMenuItems`,
`BTMenuItemButton`, `BTDataCard`, `BTDataCardHeader`, and `BTEmptyState`.
