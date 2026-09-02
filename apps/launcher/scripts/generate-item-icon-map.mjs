import { readFile, writeFile } from "node:fs/promises";

const sourceUrl = new URL("../src/data/icon_data.json", import.meta.url);
const outputUrl = new URL(
  "../src/data/item_icon_locations.json",
  import.meta.url,
);
const spellcraftSourceUrl = new URL(
  "../src/data/crafting/craft_spellcraft.json",
  import.meta.url,
);
const spellcraftOutputUrl = new URL(
  "../src/data/crafting/spellcraft_model_locations.json",
  import.meta.url,
);
const records = JSON.parse(await readFile(sourceUrl, "utf8"));
const locations = {};

// Match Array.find's existing first-record-wins behavior for duplicate models.
for (const { itemModelId, iconLocation } of records) {
  if (
    itemModelId != null &&
    iconLocation != null &&
    locations[itemModelId] === undefined
  ) {
    locations[itemModelId] = iconLocation;
  }
}

await writeFile(outputUrl, `${JSON.stringify(locations, null, 2)}\n`);

const spellcraftRecords = JSON.parse(
  await readFile(spellcraftSourceUrl, "utf8"),
);
const spellcraftModels = {};
for (const { id_nb: recipeId, model } of spellcraftRecords) {
  if (recipeId && spellcraftModels[recipeId.toLowerCase()] === undefined) {
    spellcraftModels[recipeId.toLowerCase()] = model;
  }
}
await writeFile(
  spellcraftOutputUrl,
  `${JSON.stringify(spellcraftModels, null, 2)}\n`,
);
