# Craft Recipe System

The Craft Recipe system allows players to use consumable recipe items that directly craft items without requiring the traditional crafting interface.

## How It Works

1. **CraftRecipe Item**: A special inventory item that contains a recipe ID
2. **Usage**: Right-click (use) the recipe to start crafting the item
3. **Requirements**: Player must have all required materials in inventory
4. **Success**: Item is crafted and the recipe is destroyed (consumed)
5. **Failure**: Recipe is preserved, materials are not consumed

## Creating Craft Recipe Items

### Step 1: Create the Recipe in Database

First, ensure you have a proper recipe set up in the database:

```sql
-- Example: Create a recipe entry in DbCraftedItem table
INSERT INTO CraftedItem (CraftedItemID, Id_nb, CraftingSkillType, CraftingLevel, MakeTemplated) 
VALUES (1001, 'example_sword', 1, 10, 1);

-- Add ingredients to DbCraftedXItem table
INSERT INTO CraftedXItem (CraftedItemId_nb, IngredientId_nb, Count) 
VALUES ('example_sword', 'iron_bar', 2);
INSERT INTO CraftedXItem (CraftedItemId_nb, IngredientId_nb, Count) 
VALUES ('example_sword', 'leather_strip', 1);
```

### Step 2: Create the Recipe Item Template

Create an item template for the recipe itself:

```sql
INSERT INTO ItemTemplate (
    Id_nb, 
    Name, 
    Description,
    Level,
    Object_Type,
    Item_Type,
    Model,
    Extension,      -- This field stores the Recipe ID!
    Quality,
    Weight,
    IsDropable,
    IsPickable,
    IsTradable,
    MaxCount,
    PackSize,
    ClassType       -- Set this to 'DOL.GS.CraftRecipe' to use our custom class
) VALUES (
    'recipe_example_sword',
    'Recipe: Iron Sword',
    'A detailed recipe for crafting an Iron Sword. Right-click to use.',
    10,
    41,             -- eObjectType.Magical (for miscellaneous items)
    0,              -- Generic item type
    1317,           -- Model ID for scroll/recipe appearance
    1001,           -- Recipe ID from CraftedItem table (IMPORTANT!)
    100,
    1,
    1,              -- IsDropable
    1,              -- IsPickable  
    1,              -- IsTradable
    1,              -- MaxCount (not stackable)
    1,              -- PackSize
    'DOL.GS.CraftRecipe'  -- ClassType to use our custom class
);
```

## Key Points

- **Extension Field**: Must contain the Recipe ID from the CraftedItem table
- **ClassType Field**: Must be set to `'DOL.GS.CraftRecipe'` to use the custom class
- **Object_Type**: Recommend using `41` (eObjectType.Magical) for miscellaneous items
- **Model**: Use a scroll or book model ID for visual consistency

## Usage Examples

### Example Recipe Templates

```sql
-- Recipe for a health potion
INSERT INTO ItemTemplate (
    Id_nb, Name, Description, Level, Object_Type, Item_Type, Model, Extension,
    Quality, Weight, IsDropable, IsPickable, IsTradable, MaxCount, PackSize, ClassType
) VALUES (
    'recipe_health_potion',
    'Recipe: Greater Health Potion', 
    'Instructions for brewing a powerful healing potion.',
    25, 41, 0, 1317, 2001, 100, 1, 1, 1, 1, 1, 1, 'DOL.GS.CraftRecipe'
);

-- Recipe for magical armor
INSERT INTO ItemTemplate (
    Id_nb, Name, Description, Level, Object_Type, Item_Type, Model, Extension,
    Quality, Weight, IsDropable, IsPickable, IsTradable, MaxCount, PackSize, ClassType
) VALUES (
    'recipe_mystic_robe',
    'Recipe: Mystic Robe of Power',
    'Ancient knowledge for creating a robe imbued with magical energy.',
    40, 41, 0, 1317, 3001, 100, 1, 1, 1, 1, 1, 1, 'DOL.GS.CraftRecipe'
);
```

## Player Experience

1. **Acquisition**: Players receive recipe items from quests, drops, or merchants
2. **Examination**: Right-click and select "Examine" to see what the recipe creates and what materials are needed
3. **Usage**: Right-click and select "Use" to attempt crafting
4. **Requirements**: Must have required crafting skill level and all materials
5. **Result**: On success, item is crafted and recipe is consumed

## Delve Information

When players examine a CraftRecipe, they will see:
- Standard item information
- Recipe Information section showing:
  - What item it creates
  - Required crafting skill and level
  - List of required materials with quantities
  - Usage instructions

## Technical Notes

- Recipe destruction happens automatically on successful crafting
- Failed crafting attempts preserve the recipe
- The system integrates with existing crafting skill checks and material requirements
- Experience and skill gains work the same as normal crafting
- Supports all existing recipe features (unique items, quality variations, etc.)
