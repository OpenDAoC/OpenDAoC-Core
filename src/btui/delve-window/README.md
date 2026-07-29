# Delve Window Component

The DelveWindow component provides WoW-style chat templating functionality for displaying text with interactive item links, spell references, and player names. When users hover over item links, they see detailed tooltips with item information.

## Features

- **Smart Text Parsing**: Automatically detects and converts `[type:value]` templates into interactive links
- **Multiple Template Types**: Supports items, spells, and player names with different color coding
- **Rich Tooltips**: Hover over item links to see detailed item information including stats, bonuses, and properties
- **Visual Feedback**: Items (blue), spells (purple), players (green), missing items (red)
- **Game-style UI**: Follows the existing BTUI design patterns and styling

## Usage

```tsx
import DelveWindow from "./btui/delve-window";

const MyComponent = () => {
  const items = [
    {
      id: "clothcap",
      name: "Cloth Cap",
      model: 822,
      level: 5,
      object_type: 32, // Cloth armor
      dps_af: 12,
      spd_abs: 0,
      count: 1,
      Bonus0Type: 1, // Strength
      Bonus0: 3,
      Bonus1Type: 10, // Max Health
      Bonus1: 12,
    },
    // ... more items
  ];

  const text = `Check out this amazing [item:clothcap] for new players! 
               [player:Gandalf] recommends using [spell:Shield] with it.`;

  return <DelveWindow text={text} items={items} />;
};
```

## Props

### DelveWindowProps

| Prop    | Type             | Description                                   |
| ------- | ---------------- | --------------------------------------------- |
| `text`  | `string`         | The text content with embedded item templates |
| `items` | `TemplateItem[]` | Array of items available for templating       |

### TemplateItem Interface

| Property                    | Type      | Required | Description                                     |
| --------------------------- | --------- | -------- | ----------------------------------------------- |
| `id`                        | `string`  | ✓        | Unique identifier used in `[item:id]` templates |
| `name`                      | `string`  | ✓        | Display name of the item                        |
| `model`                     | `number`  | ✓        | Item model ID for icon display                  |
| `level`                     | `number`  | ✓        | Item level                                      |
| `object_type`               | `number`  | ✓        | Item type (armor, weapon, etc.)                 |
| `dps_af`                    | `number`  |          | DPS for weapons, Armor Factor for armor         |
| `spd_abs`                   | `number`  |          | Speed for weapons, Absorption for armor         |
| `damage_type`               | `number`  |          | Damage type for weapons                         |
| `count`                     | `number`  |          | Item count/quantity                             |
| `isTrash`                   | `boolean` |          | Whether item is salvage loot                    |
| Additional Bonus Properties | `any`     |          | Item bonuses (Bonus0Type, Bonus0, etc.)         |

## Template Syntax

Use the format `[type:value]` where `type` is the template type and `value` is the identifier.

### Supported Template Types

| Type     | Syntax          | Description                   | Color  |
| -------- | --------------- | ----------------------------- | ------ |
| `item`   | `[item:id]`     | Item references with tooltips | Blue   |
| `spell`  | `[spell:name]`  | Spell names                   | Purple |
| `player` | `[player:name]` | Player names                  | Green  |

### Examples:

- `[item:clothcap]` → Displays as `[Cloth Cap]` (clickable, blue background with tooltip)
- `[spell:Fireball]` → Displays as `[Fireball]` (purple background)
- `[player:Merlin]` → Displays as `[Merlin]` (green background)
- `[item:missingitem]` → Displays as `[missingitem]` (red background, indicates missing item)

## Styling

The component uses existing BTUI styles and classes:

- Item links use blue styling for existing items
- Missing items use red styling
- Tooltips use the existing `ItemTooltip` component
- Window follows standard BTUI window patterns

## Integration with Game Systems

The component is designed to work with:

- DAoC item system (object types, damage types, properties)
- Existing tooltip system
- BTUI window management
- Electron window controls

## Example

See `example.tsx` for a complete working example with sample data that demonstrates:

- Multiple item types (armor, weapons)
- Different item qualities and levels
- Missing item handling
- Complex text formatting with multiple embedded items
