import { useEffect, useState } from "react";
import DAoCButton from "../components/DAoCButton";
import Craft from ".";
import { eCraftingSkill } from "../../util";
import { InventoryItem } from "../auctionhouse";
import { PlayerInfo } from "../api/player";

const ingredient = (
  id: string,
  name: string,
  model: number,
  price: number,
) => ({
  id_nb: id,
  name,
  model,
  price,
});

const item = (overrides: Partial<InventoryItem>): InventoryItem =>
  ({
    id_nb: "asterite_exceptional_great_sword2",
    objectId: "asterite_exceptional_great_sword2",
    name: "asterite exceptional great sword",
    model: 6,
    price: 1085400,
    secondsSinceList: 0,
    count: 1,
    level: 41,
    isTradable: true,
    object_type: 11,
    item_type: 12,
    hand: 0,
    dps_af: 165,
    spd_abs: 42,
    conditionPercent: 100,
    quality: 99,
    ...overrides,
  }) as InventoryItem;

const playerInfo: PlayerInfo = {
  isValid: true,
  name: "Edrin",
  level: 50,
  realm: 2,
  classId: 25,
  className: "Skald",
  craftSkill: "Weaponcrafting",
  craftSkillValue: 872,
  craftSkills: {
    WeaponCrafting: 872,
    ArmorCrafting: 410,
    SpellCrafting: 320,
    WoodWorking: 640,
    MetalWorking: 760,
    LeatherCrafting: 580,
    ClothWorking: 500,
    Alchemy: 250,
    Tailoring: 300,
    Fletching: 450,
  },
  zoneId: 0,
  thidParticipationEffort: 0,
  thidParticipationNextTick: 0,
  inRvr: false,
  currentGameLoopTime: 0,
  allCharactersInfo: [],
};

const inventoryItems: InventoryItem[] = [
  item({
    id_nb: "asterite_metal_bars",
    objectId: "asterite_metal_bars_stack",
    name: "asterite metal bars",
    model: 519,
    price: 22680,
    count: 31,
    object_type: 0,
    item_type: 40,
    slot: 40,
  }),
  item({
    id_nb: "ebonwood_wooden_boards",
    objectId: "ebonwood_wooden_boards_stack",
    name: "ebonwood wooden boards",
    model: 520,
    price: 9720,
    count: 5,
    object_type: 0,
    item_type: 40,
    slot: 41,
  }),
  item({
    id_nb: "runed_leather_squares",
    objectId: "runed_leather_squares_stack",
    name: "runed leather square",
    model: 521,
    price: 9720,
    count: 0,
    object_type: 0,
    item_type: 40,
    slot: 42,
  }),
];

const recipes = [
  {
    id: 3866,
    id_nb: "asterite_exceptional_great_sword2",
    name: "asterite exceptional great sword",
    model: 6,
    realm: 2,
    skill: 840,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 47 },
      { id_nb: "ebonwood_wooden_boards", count: 1 },
      { id_nb: "runed_leather_squares", count: 1 },
    ],
    item: item({
      id_nb: "asterite_exceptional_great_sword2",
      objectId: "asterite_exceptional_great_sword2",
      name: "asterite exceptional great sword",
      model: 6,
      price: 1085400,
      object_type: 11,
      item_type: 12,
      level: 41,
    }),
  },
  {
    id: 3854,
    id_nb: "asterite_exceptional_battle_axe2",
    name: "asterite exceptional battle axe",
    model: 9,
    realm: 2,
    skill: 840,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 44 },
      { id_nb: "ebonwood_wooden_boards", count: 12 },
    ],
    item: item({
      id_nb: "asterite_exceptional_battle_axe2",
      objectId: "asterite_exceptional_battle_axe2",
      name: "asterite exceptional battle axe",
      model: 9,
      price: 1114560,
      object_type: 13,
      item_type: 12,
      level: 41,
    }),
  },
  {
    id: 3848,
    id_nb: "asterite_fortified_great_hammer2",
    name: "asterite fortified great hammer",
    model: 17,
    realm: 2,
    skill: 850,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 40 },
      { id_nb: "ebonwood_wooden_boards", count: 12 },
    ],
    item: item({
      id_nb: "asterite_fortified_great_hammer2",
      objectId: "asterite_fortified_great_hammer2",
      name: "asterite fortified great hammer",
      model: 17,
      price: 1023840,
      object_type: 12,
      item_type: 12,
      level: 41,
    }),
  },
  {
    id: 3872,
    id_nb: "asterite_fortified_great_sword2",
    name: "asterite fortified great sword",
    model: 6,
    realm: 2,
    skill: 850,
    ingredients: [
      { id_nb: "asterite_metal_bars", count: 47 },
      { id_nb: "ebonwood_wooden_boards", count: 1 },
      { id_nb: "runed_leather_squares", count: 1 },
    ],
    item: item({
      id_nb: "asterite_fortified_great_sword2",
      objectId: "asterite_fortified_great_sword2",
      name: "asterite fortified great sword",
      model: 6,
      price: 1085400,
      object_type: 11,
      item_type: 12,
      level: 41,
    }),
  },
];

const ingredients = [
  ingredient("asterite_metal_bars", "asterite metal bars", 519, 22680),
  ingredient("ebonwood_wooden_boards", "ebonwood wooden boards", 520, 9720),
  ingredient("runed_leather_squares", "runed leather square", 521, 9720),
];

export default function CraftScreenshotHarness() {
  const [chosenCraftSkill, setChosenCraftSkill] = useState(
    eCraftingSkill.WeaponCrafting,
  );

  useEffect(() => {
    localStorage.setItem(
      `craftRecipes_${eCraftingSkill.WeaponCrafting}_realm${playerInfo.realm}`,
      JSON.stringify({
        expireTime: Date.now() + 60 * 60 * 1000,
        success: true,
        recipes,
        ingredients,
      }),
    );
  }, []);

  return (
    <div className="text-white">
      <div className="bg_craft_enhance relative h-[580px] w-[850px] overflow-hidden ysabeau">
        <div className="absolute inset-x-0 top-[38px] bottom-[40px] pl-[11px] pr-[34px] overflow-hidden">
          <Craft
            playerInfo={playerInfo}
            updatePlayerInfo={() => {}}
            chosenCraftSkill={chosenCraftSkill}
            setChosenCraftSkill={setChosenCraftSkill}
            inventoryItems={inventoryItems}
            refetchInventory={() => {}}
          />
        </div>
        <div className="absolute inset-x-0 bottom-0 flex h-[40px] items-end justify-start pb-1 pl-2 pr-2.5">
          <DAoCButton disabled className="w-32 ysabeauBold">
            Craft
          </DAoCButton>
          <DAoCButton disabled={false} className="ml-2 w-32 ysabeauBold">
            Enhance
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}
