import { eObjectType } from "../../util";
import itemtypes from "../../data/itemtypes.json";
import {
  Menu,
  ParentCategory,
  ItemTypesConfig,
  JEWELRY_ITEMS,
  SHIELD_TYPES,
} from "./types";

function createMenuFromParent(parent: ParentCategory): Menu {
  const menu: Menu = {
    name: parent.name,
    value: parent.name,
    key: parent.name,
    children: [],
    searchData: { name: parent.name },
  };

  if (parent.name === "Jewelry") {
    menu.children = JEWELRY_ITEMS.map((item) => ({
      ...item,
      // Keep jewelry child keys in the same hierarchical format as other categories.
      key: `${menu.key}.${item.value}`,
    }));
    return menu;
  }

  for (const objectType of parent.objectTypeDumps) {
    const childMenu: Menu = {
      name: objectType.name,
      value: objectType.objectType.toString(),
      key: `${menu.key}.${objectType.name}`,
      children: [],
      searchData: { objectType: objectType.objectType, itemType: 0 },
    };

    if (objectType.itemTypes) {
      for (const itemType of objectType.itemTypes) {
        childMenu.children!.push({
          name: itemType.name,
          value: itemType.itemType.toString(),
          key: `${menu.key}.${objectType.name}.${itemType.name}`,
          searchData: {
            objectType: objectType.objectType,
            itemType: itemType.itemType,
          },
        });
      }
    }

    menu.children!.push(childMenu);
  }

  return menu;
}

function addShieldTypesToMenu(menus: Menu[]): void {
  const weaponsMenu = menus.find((m) => m.name === "Weapons");
  const shieldMenu = weaponsMenu?.children?.find((c) => c.name === "Shield");
  if (shieldMenu?.children) {
    shieldMenu.children.push(...SHIELD_TYPES);
  }
}

export function buildMenusFromItemTypes(realmId: string): Menu[] {
  const config = itemtypes as ItemTypesConfig;
  const realmData = config[realmId] ?? config["3"]; // Default to realm 3 (Hibernia)

  const menus = realmData.map(createMenuFromParent);

  menus.push({
    name: "Potions",
    value: "Potions",
    key: "Potions",
    searchData: { objectType: eObjectType.Magical, itemType: 40 },
  });

  addShieldTypesToMenu(menus);

  return menus;
}
