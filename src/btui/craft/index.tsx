import React, {
  useEffect,
  useMemo,
  useRef,
  useState,
  useCallback,
} from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  AppConfigFlag,
  craftSkills,
  eCraftingSkill,
  getCraftSkillName,
  getItemImageUrl2,
  getRealmName,
} from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";

import "react-toastify/dist/ReactToastify.css";
import { toast } from "react-toastify";
import { useInterval } from "../../hooks/useInterval";
import { buyIngredients, craftItem, craftItemQueue } from "../api/inventory";
import {
  emitCraftOrdersChanged,
  getMyBidPrices,
  getMyCraftOrders,
} from "../api/craftOrders";
import { changeCraftSkill, PlayerInfo } from "../api/player";
import ItemTooltip from "../components/ItemTooltip";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";
import spellcraftModelLocations from "../../data/crafting/spellcraft_model_locations.json";

const SC_MODEL_MAP: Record<string, number> = {};
const SC_RECIPE_MAP: Record<string, any> = {};
for (const r of spellcraftData as any[]) {
  if (!r.id_nb) continue;
  const key = r.id_nb.toLowerCase();
  SC_MODEL_MAP[key] = r.model;
  SC_RECIPE_MAP[key] = r;
}
Object.assign(SC_MODEL_MAP, spellcraftModelLocations);
const RECIPE_VISIBILITY_SKILL_BUFFER = 200;
import Tooltip from "rc-tooltip";
import { Menu, MenuButton, MenuItems, MenuItem } from "@headlessui/react";
import { FaClipboardList, FaPlus, FaSyncAlt } from "react-icons/fa";
import { httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";
import { useQuery } from "@tanstack/react-query";
import DAoCGold from "../components/DAoCGold";
import { useClientStore } from "../../store/clientStore";
import craftCategories from "../../data/craft_categories.json";
import {
  KeepReforgeOrder,
  getKeepReforgeCrafterOrders,
  startKeepReforge,
} from "../api/keepReforge";
import {
  TownOrderNeed,
  TownOrderNpc,
  TownOrdersResponse,
  getTownCraftOrders,
} from "../api/townOrders";
import {
  getAssignedOrderCancelState,
  getCancelOrderErrorMessage,
  getCraftItemClassName,
  getCraftItemColor,
  getCraftSkill,
  onBuyIngredients,
} from "../utils/craftUtils";
const OrderCraftModal = React.lazy(() => import("./OrderCraftModal"));
import { NewCraftOrderModal } from "../craftorder/NewCraftOrderModal";
import {
  BTButton,
  BTChip,
  BTContentWell,
  BTDataCard,
  BTDataCardHeader,
  BTEmptyState,
  BTHeaderBar,
  BTHeaderButton,
  BTIconTextButton,
  BTItemSlot,
  BTListRowButton,
  BTMenuButton,
  BTMenuItemButton,
  BTMenuItems,
  BTPanel,
  BTProgressBar,
  BTSearchField,
  BTSectionLabel,
  BTTextField,
  BTTabsN,
  BTTextButton,
  BTText,
} from "../design-system";

// Memoized component for craft item buttons to prevent unnecessary re-renders
const CraftItemButton = React.memo(
  ({
    item,
    playerInfo,
    chosenCraftSkill,
    selectedItem,
    onSelect,
    onAddToQueue,
    categoryName = "",
  }: {
    item: CraftRecipe;
    playerInfo: PlayerInfo;
    chosenCraftSkill: eCraftingSkill;
    selectedItem?: CraftRecipe;
    onSelect: (item: CraftRecipe) => void;
    onAddToQueue: (item: CraftRecipe, count: number) => void;
    categoryName?: string;
  }) => {
    const { iconVersion } = useIconVersion();
    const displayName = categoryName
      ? item.name.replace(" " + categoryName, "")
      : item.name;
    const difficultyClassName = getCraftItemClassName(
      playerInfo,
      chosenCraftSkill,
      item,
    );
    const difficultyColor = getCraftItemColor(
      playerInfo,
      chosenCraftSkill,
      item,
    );

    return (
      <div className="flex w-full items-center gap-[4px]">
        <BTListRowButton
          tabIndex={-1}
          onFocus={(e) => e.target.blur()}
          onClick={() => onSelect(item)}
          compact
          surface="embedded"
          selected={selectedItem === item}
          className={`${difficultyClassName} min-w-0 flex-1 px-[6px] text-sm`}
        >
          <Tooltip
            overlayClassName="pop-in pointer-events-none"
            destroyTooltipOnHide={true}
            placement="right"
            trigger={["hover"]}
            getTooltipContainer={() => document.body}
            overlay={
              <ItemTooltip
                playerLevel={playerInfo?.level || 1}
                showIcon={false}
                item={item.item}
              />
            }
          >
            <BTItemSlot
              background={getItemImageUrl2(
                item?.item?.model,
                categoryName ? 0.75 : 1,
                iconVersion,
              )}
              size={categoryName ? 24 : 32}
              surface="flat"
            />
          </Tooltip>
          <BTText
            as="div"
            size="text-sm"
            truncate
            className="flex-1"
            style={{ color: difficultyColor }}
          >
            {displayName}
          </BTText>
          <BTChip
            surface="flat"
            tone="soft"
            className="ml-auto px-[5px] py-[1px] text-[13px] leading-[13px]"
            style={{ color: difficultyColor }}
          >
            {item.skill}
          </BTChip>
        </BTListRowButton>
        <BTButton
          type="icon"
          variant="toolbar"
          surface="flat"
          onClick={() => onAddToQueue(item, 1)}
          icon={<FaPlus aria-hidden="true" />}
          className="!h-[24px] !min-h-[24px] !w-[24px] !min-w-[24px] p-0"
          aria-label="Add to queue"
          title="Add to queue"
        >
          Add to queue
        </BTButton>
      </div>
    );
  },
);

CraftItemButton.displayName = "CraftItemButton";

/*
async function customizeTauriWindow() {
  await invoke('customize_window');
}*/

interface Props {
  chosenCraftSkill: eCraftingSkill;
  inventoryItems: InventoryItem[];
  refetchInventory: () => void;
  playerInfo?: PlayerInfo;
  updatePlayerInfo: () => void;
  setChosenCraftSkill: (skill: eCraftingSkill) => void;
  showOrdersPanel: boolean;
  setShowOrdersPanel: (v: boolean) => void;
  /** Switches to the template builder tab, optionally on a specific view. */
  openTemplateBuilder: (view?: string) => void;
  windowExtraData?: CraftWindowExtraData | null;
}

export interface CraftWindowExtraData {
  ordersTab?: string;
  targetNpcId?: string;
  npcId?: string;
  focusTownNpc?: boolean;
  templateView?: string;
}

interface PendingTownCraft {
  npc: TownOrderNpc;
  need: TownOrderNeed;
}

const MATERIAL_COST_PARTIAL_HINT =
  "Switch to the tradeskill that crafts this item to price its materials.";

const EMPTY_CRAFT_RECIPES: CraftRecipesResponse = {
  success: false,
  recipes: [],
  ingredients: [],
};

const CRAFT_RECIPE_CACHE_MS = 1200000;

// Recipes + ingredient prices for one tradeskill, cached in localStorage for
// 20 minutes. The cache key is shared with the template builder.
async function fetchRecipesForSkill(
  skill: eCraftingSkill,
  realm: number,
): Promise<CraftRecipesResponse> {
  const cacheKey = `craftRecipes_${skill}_realm${realm}`;
  const cached = localStorage.getItem(cacheKey);
  if (cached) {
    try {
      const parsed = JSON.parse(cached);
      if (parsed.expireTime > Date.now()) return parsed;
    } catch {}
    localStorage.removeItem(cacheKey);
  }

  const response: any = await httpPost(`craft/recipes`, { type: skill, realm });
  if (!response?.success) return EMPTY_CRAFT_RECIPES;

  const data: CraftRecipesResponse = response.recipes;
  if (data?.success) {
    localStorage.setItem(
      cacheKey,
      JSON.stringify({
        recipes: data.recipes,
        ingredients: data.ingredients,
        expireTime: Date.now() + CRAFT_RECIPE_CACHE_MS,
      }),
    );
  }
  return data ?? EMPTY_CRAFT_RECIPES;
}

const MOCK_CRAFT_ORDER_STATS = {
  armor: {
    itemName: "Tempered duskwood recurve bow",
    minQuality: 99,
  },
  gems: [
    { itemName: "Earthen essence jewel", itemIdNb: "mock_gem_earth" },
    { itemName: "Airy shielding jewel", itemIdNb: "mock_gem_air" },
    { itemName: "Fiery precision jewel", itemIdNb: "mock_gem_fire" },
    { itemName: "Watery vigor jewel", itemIdNb: "mock_gem_water" },
  ],
};

const MOCK_BROWSE_PLAYERS = [
  {
    playerName: "Aelric",
    orders: [
      {
        id: "mock-browse-1",
        itemName: "Tempered duskwood recurve bow",
        itemIdNb: "mock_duskwood_bow",
        itemStats: MOCK_CRAFT_ORDER_STATS,
      },
      {
        id: "mock-browse-2",
        itemName: "Runecarved shod staff",
        itemIdNb: "mock_shod_staff",
        itemStats: {
          armor: { itemName: "Runecarved shod staff", minQuality: 98 },
          gems: [
            { itemName: "Mystic focus jewel", itemIdNb: "mock_gem_focus" },
            { itemName: "Earthen warding jewel", itemIdNb: "mock_gem_ward" },
          ],
        },
      },
    ],
  },
  {
    playerName: "Brenna",
    orders: [
      {
        id: "mock-browse-3",
        itemName: "Balanced weighted throwing axes",
        itemIdNb: "mock_throwing_axes",
        itemStats: {
          armor: {
            itemName: "Balanced weighted throwing axes",
            minQuality: 97,
          },
          gems: [{ itemName: "Quickness jewel", itemIdNb: "mock_gem_quick" }],
        },
      },
    ],
  },
  {
    playerName: "Cairbre",
    orders: [
      {
        id: "mock-browse-4",
        itemName: "Hardened blunt arrows",
        itemIdNb: "mock_blunt_arrows",
        itemStats: {
          armor: { itemName: "Hardened blunt arrows", minQuality: 96 },
          gems: [],
        },
      },
    ],
  },
];

const MOCK_ASSIGNED_ORDERS = [
  {
    id: "mock-assigned-1",
    ordererName: "Muirenn",
    itemName: "Gleaming composite bow",
    itemIdNb: "mock_composite_bow",
    totalEscrowed: 1850000,
    cancelMinutesRemaining: 0,
    itemStats: {
      armor: { itemName: "Gleaming composite bow", minQuality: 99 },
      gems: [
        { itemName: "Dexterity jewel", itemIdNb: "mock_gem_dex" },
        { itemName: "Archery focus jewel", itemIdNb: "mock_gem_archery" },
      ],
    },
  },
  {
    id: "mock-assigned-2",
    ordererName: "Toran",
    itemName: "Balanced shod staff",
    itemIdNb: "mock_balanced_staff",
    totalEscrowed: 740000,
    cancelMinutesRemaining: 1145,
    itemStats: {
      armor: { itemName: "Balanced shod staff", minQuality: 98 },
      gems: [{ itemName: "Power reserve jewel", itemIdNb: "mock_gem_power" }],
    },
  },
];

const MOCK_TOWN_ORDERS_RESPONSE: TownOrdersResponse = {
  success: true,
  inTown: true,
  townName: "Cotswold",
  searchRadius: 2500,
  npcs: [],
};

const MOCK_TOWN_ORDERS: TownOrderNpc[] = [
  {
    npcId: "mock-town-1",
    npcName: "Quartermaster Elowen",
    guildName: "Cotswold Watch",
    level: 35,
    regionId: 1,
    x: 560221,
    y: 512320,
    z: 2430,
    distance: 380,
    isFocused: true,
    isHighCraftReferral: false,
    needs: [
      {
        orderId: "mock-town-need-1",
        recipeId: "mock_longbow_recipe",
        displayName: "Reinforced patrol longbow",
        itemName: "Reinforced patrol longbow",
        model: 854,
        objectType: 9,
        itemLevel: 31,
        slot: 0,
        slotName: "Two Hand",
        craftSkill: eCraftingSkill.Fletching,
        craftSkillName: "Fletching",
        craftSkillValue: 640,
        recipeCraftLevel: 620,
        minimumItemLevel: 30,
        rewardMoney: 118500,
        rewardText: "11g 85s",
        craftPointReward: 6,
      },
      {
        orderId: "mock-town-need-2",
        recipeId: "mock_arrows_recipe",
        displayName: "Bundle of siege-point arrows",
        itemName: "Bundle of siege-point arrows",
        model: 845,
        objectType: 40,
        itemLevel: 28,
        slot: 0,
        slotName: "Ammo",
        craftSkill: eCraftingSkill.Fletching,
        craftSkillName: "Fletching",
        craftSkillValue: 560,
        recipeCraftLevel: 540,
        minimumItemLevel: 27,
        rewardMoney: 76000,
        rewardText: "7g 60s",
        craftPointReward: 4,
      },
    ],
  },
  {
    npcId: "mock-town-2",
    npcName: "Bowyer Cedric",
    guildName: "Market Craft Hall",
    level: 42,
    regionId: 1,
    x: 560622,
    y: 511940,
    z: 2430,
    distance: 620,
    isFocused: false,
    isHighCraftReferral: false,
    needs: [
      {
        orderId: "mock-town-need-3",
        recipeId: "mock_staff_recipe",
        displayName: "Polished shod staff",
        itemName: "Polished shod staff",
        model: 19,
        objectType: 8,
        itemLevel: 35,
        slot: 0,
        slotName: "Two Hand",
        craftSkill: eCraftingSkill.Fletching,
        craftSkillName: "Fletching",
        craftSkillValue: 720,
        recipeCraftLevel: 700,
        minimumItemLevel: 34,
        rewardMoney: 142000,
        rewardText: "14g 20s",
        craftPointReward: 8,
      },
    ],
  },
];

const MOCK_KEEP_REFORGE_ORDERS: KeepReforgeOrder[] = [
  {
    orderId: "mock-keep-1",
    keepId: 12,
    keepName: "Caer Berkstead",
    ownerName: "Seren",
    itemName: "Veteran scout longbow",
    itemLevel: 45,
    itemModel: 854,
    originalUtility: 61,
    finalUtility: 78,
    requiredCraftSkill: eCraftingSkill.Fletching,
    requiredCraftSkillName: "Fletching",
    requiredMaterialId: "",
    requiredMaterialName: "",
    materialsRequired: 18,
    materialsDeposited: 18,
    albionResourcesRequired: 120,
    midgardResourcesRequired: 0,
    hiberniaResourcesRequired: 0,
    albionResourcesStored: 120,
    midgardResourcesStored: 0,
    hiberniaResourcesStored: 0,
    feedBlocksRequired: 3,
    feedBlocksCompleted: 1,
    feedBlockSeconds: 1800,
    nextFeedSeconds: 900,
    status: 2,
    statusName: "awaiting crafter",
    secondsRemaining: 7200,
    isMine: false,
    canDeposit: false,
    canStart: true,
    canClaim: false,
    canCancel: false,
    canEditStats: false,
    stats: [
      { property: 1, value: 22 },
      { property: 19, value: 7 },
    ],
  },
  {
    orderId: "mock-keep-2",
    keepId: 14,
    keepName: "Caer Benowyc",
    ownerName: "Dafydd",
    itemName: "Watch captain's shod staff",
    itemLevel: 41,
    itemModel: 19,
    originalUtility: 54,
    finalUtility: 69,
    requiredCraftSkill: eCraftingSkill.Fletching,
    requiredCraftSkillName: "Fletching",
    requiredMaterialId: "",
    requiredMaterialName: "",
    materialsRequired: 12,
    materialsDeposited: 12,
    albionResourcesRequired: 80,
    midgardResourcesRequired: 0,
    hiberniaResourcesRequired: 0,
    albionResourcesStored: 80,
    midgardResourcesStored: 0,
    hiberniaResourcesStored: 0,
    feedBlocksRequired: 2,
    feedBlocksCompleted: 2,
    feedBlockSeconds: 1200,
    nextFeedSeconds: 0,
    status: 2,
    statusName: "awaiting crafter",
    secondsRemaining: 3600,
    isMine: false,
    canDeposit: false,
    canStart: true,
    canClaim: false,
    canCancel: false,
    canEditStats: false,
    stats: [
      { property: 2, value: 19 },
      { property: 20, value: 5 },
    ],
  },
];

function Craft({
  chosenCraftSkill,
  setChosenCraftSkill,
  inventoryItems,
  refetchInventory,
  playerInfo,
  updatePlayerInfo,
  showOrdersPanel,
  setShowOrdersPanel,
  openTemplateBuilder,
  windowExtraData,
}: Props) {
  const { iconVersion } = useIconVersion();
  const [craftOrderModal, setCraftOrderModal] = useState<any | null>(null);
  const [showNewOrderModal, setShowNewOrderModal] = useState(false);
  const [selectedItem, setSelectedItem] = useState<CraftRecipe | undefined>(
    undefined,
  ); //craftData[0]);
  const [countToCraft, setCountToCraft] = useState<number>(1);

  // Queue system state
  const [craftQueue, setCraftQueue] = useState<
    Array<{ item: CraftRecipe; count: number }>
  >([]);
  const [isProcessingQueue, setIsProcessingQueue] = useState<boolean>(false);
  const [currentQueueIndex, setCurrentQueueIndex] = useState<number>(-1);
  const [queueProgress, setQueueProgress] = useState<number>(0);

  const [percentage, setPercentage] = useState<number>(0);

  const [craftingItem, setCraftingItem] = useState<any>(null);
  const [buyError, setBuyError] = useState<string>("");
  const [buyErrorFading, setBuyErrorFading] = useState(false);
  const [openedCategories, setOpenedCategories] = useState<string[]>([]);
  const hasAutoSelectedInitialItemRef = useRef(false);

  useEffect(() => {
    setSearchTerm("");
    setSearchItemsToShow([]);
    setSelectedItem(undefined);
  }, [chosenCraftSkill]);

  useEffect(() => {
    if (!buyError) {
      setBuyErrorFading(false);
      return;
    }
    const fadeTimer = setTimeout(() => setBuyErrorFading(true), 3300);
    const clearTimer = setTimeout(() => {
      setBuyError("");
      setBuyErrorFading(false);
    }, 4000);
    return () => {
      clearTimeout(fadeTimer);
      clearTimeout(clearTimer);
    };
  }, [buyError]);

  const [searchItemsToShow, setSearchItemsToShow] = useState<any[]>([]);
  const [searchTerm, setSearchTerm] = useState<string>("");
  const [config] = useState<{
    gamePath: string;
    lastPatchVersion?: string;
    devMode: boolean;
    keyBindings?: {
      craft: string;
      map: string;
      journal: string;
    };
  }>();
  // let saved = localStorage.getItem("chosenCraftSkill");
  // if (saved) {
  //     setChosenCraftSkill(parseInt(saved));
  // }

  useEffect(() => {
    // this hook will get called every time myArr has changed
    // perform some action every time myArr is updated
    console.debug("Updated State", config);
  }, [config]);

  const fetchCraftRecipes = async (): Promise<CraftRecipesResponse> => {
    if (!playerInfo) return EMPTY_CRAFT_RECIPES;
    return fetchRecipesForSkill(chosenCraftSkill, playerInfo.realm);
  };

  const key = `crafting_${chosenCraftSkill}_realm${playerInfo?.realm}_recipes`;

  console.log(`[Craft] key ${key}`);
  const { data: craftRecipes } = useQuery({
    queryKey: [key],
    queryFn: fetchCraftRecipes,
    enabled: !!playerInfo,
    staleTime: 120000,
  });

  // Order cards price spellcraft gems, which are rarely the crafter's own
  // tradeskill — pull that ingredient price list separately (same 20m cache).
  const { data: spellcraftRecipes } = useQuery({
    queryKey: [`crafting_spellcraft_realm${playerInfo?.realm}_ingredients`],
    queryFn: () =>
      fetchRecipesForSkill(eCraftingSkill.SpellCrafting, playerInfo!.realm),
    enabled:
      !!playerInfo &&
      showOrdersPanel &&
      chosenCraftSkill !== eCraftingSkill.SpellCrafting,
    staleTime: 1200000,
  });

  // id_nb (lowercase) -> unit price in copper
  const ingredientPrices = useMemo(() => {
    const map: Record<string, number> = {};
    for (const source of [craftRecipes, spellcraftRecipes]) {
      for (const ing of source?.ingredients ?? []) {
        if (ing.id_nb) map[ing.id_nb.toLowerCase()] = ing.price ?? 0;
      }
    }
    return map;
  }, [craftRecipes, spellcraftRecipes]);

  const appConfig = useClientStore((state) => state.config);
  console.log(`[Craft] appConfig: ${JSON.stringify(appConfig)}`);

  const { data: manualCraftCategories, refetch: refetchManualCraftCategories } =
    useQuery({
      queryKey: [`manualCraftCategories`],
      queryFn: async () => {
        return craftCategories as ManualCraftCategories;
      },
      enabled: !!playerInfo,
      staleTime: 120000,
    });

  const parentCraftCategories = useMemo(() => {
    if (!playerInfo) {
      console.log("[Craft] parentCraftCategories - No player info yet");
      return [];
    }
    if (!craftRecipes) {
      console.log("[Craft] parentCraftCategories - No craft recipes yet");
      return [];
    }

    const playerCraftSkill = getCraftSkill(playerInfo, chosenCraftSkill);
    const cd = craftRecipes.recipes?.filter(
      (a) => a.skill <= playerCraftSkill + RECIPE_VISIBILITY_SKILL_BUFFER,
    );
    if (!selectedItem && !hasAutoSelectedInitialItemRef.current) {
      hasAutoSelectedInitialItemRef.current = true;
      setSelectedItem(cd[0]);
    }

    const playerRealmStr = getRealmName(playerInfo?.realm || 0);
    let categories: CraftCategory[] = [
      {
        items: cd,
        name: "All",
      },
    ];
    cd.sort((a, b) => a.skill - b.skill);

    const fullChosenCraftSkill = craftSkills.find(
      (a) => a.value === chosenCraftSkill,
    );
    const skillCategory = manualCraftCategories?.skillCategories?.find(
      (a: any) =>
        a.skill.toLowerCase() === fullChosenCraftSkill?.name.toLowerCase() &&
        a.realm.toLowerCase() === playerRealmStr.toLowerCase(),
    );

    for (let craftItem of cd) {
      let split = craftItem.name.split(" ");

      let categoryName = "";
      if (split.length >= 3) {
        categoryName = split[split.length - 2] + " " + split[split.length - 1];
      } else if (split.length >= 2) {
        categoryName = split[split.length - 1];
      } else {
        categoryName = craftItem.name;
      }
      if (!categoryName.endsWith("s")) {
        //categoryName += "s";
      }

      let overrided = false;
      if (manualCraftCategories?.skillCategories && skillCategory) {
        const exists = skillCategory?.categories?.find((a: any) =>
          a.items.includes(craftItem.id_nb),
        );
        if (exists) {
          categoryName = exists.name;
          overrided = true;
        }
      }
      if (!overrided) {
        const overrideName = manualCraftCategories?.renameCategories?.find(
          (a: any) => a.from.toLowerCase() === categoryName.toLowerCase(),
        );
        if (overrideName) {
          categoryName = overrideName.to;
        }
      }
      let category = categories.find(
        (a: any) => a.name.toLowerCase() === categoryName.toLowerCase(),
      );
      if (!category) {
        category = {
          name: categoryName,
          items: [],
        };
        categories.push(category);
      }
      if (
        playerCraftSkill + RECIPE_VISIBILITY_SKILL_BUFFER >=
        craftItem.skill
      ) {
        category.items.push(craftItem);
      }
    }

    let localParentCategories = [];
    for (let category of categories) {
      let parentCategoryName = category.name.includes(" ")
        ? category.name.split(" ")[0]
        : "parent";
      let existingParent: any = localParentCategories.find(
        (b) => b.name === parentCategoryName,
      );
      if (!existingParent) {
        existingParent = {
          name: parentCategoryName,
          children: [],
          lowestSkill: 1000,
        };
        localParentCategories.push(existingParent);
      }
      existingParent.children.push(category);
      for (let item of category.items) {
        existingParent.lowestSkill = Math.min(
          existingParent.lowestSkill,
          item.skill,
        );
      }
      //console.log("[Craft] existingPArent", existingParent);
    }
    localParentCategories.sort((a, b) => {
      return a.lowestSkill - b.lowestSkill;
    });
    /*
    categories.sort((a: CraftCategory, b: CraftCategory) => {
      return a.name.localeCompare(b.name);
    })*/
    /*
     categories.sort((a: CraftCategory, b: CraftCategory) => {
       let aLowest = 0;
       for (let item of a.items) {
         aLowest = Math.min(aLowest, item.skill);
       }
       let bLowest = 0;
       for (let item of b.items) {
         bLowest = Math.min(bLowest, item.skill);
       }
       return aLowest - bLowest;
     })*/
    // setCraftCategories(categories);
    //setCraftData(cd);

    return localParentCategories;
    // Note: inventoryItems is intentionally NOT included here - it was only used for a null check
    // but caused the entire expensive computation to re-run on every inventory change (memory leak)
  }, [playerInfo, chosenCraftSkill, craftRecipes, manualCraftCategories]);

  useInterval(
    () => {
      setPercentage((a) => {
        if (a >= 100) {
          return 0;
        }
        return a + 1;
      });
    },
    craftingItem ? 33 : null,
  );

  const getIngredientClassName = useCallback((ingredient: any) => {
    /*
    console.log("[Craft] ingredient", ingredient);
    console.log("[Craft] invitems", inventoryItems);

    const ingredientCountRequired = ingredient.count * countToCraft;
    const validItems = inventoryItems.filter(a => a.id_nb === ingredient.id_nb);
    let count = 0;
    for (let valid of validItems) {
      count += valid.count;
    }*/
    if (ingredient.currentCount < ingredient.needed) {
      return "text-neutral-500";
    }
    return "text-white";
  }, []);

  const selectedRecipe = useMemo(() => {
    if (!selectedItem) return undefined;

    let ingredients: {
      id_nb: string;
      needed: number;
      currentCount: number;
      info?: CraftRecipeIngredient;
    }[] = [];
    for (let ingredient of selectedItem.ingredients) {
      const ingredientItem = craftRecipes?.ingredients.find(
        (a) => a.id_nb === ingredient.id_nb,
      );
      const currentCount = inventoryItems
        ?.filter((b) => b.id_nb === ingredient.id_nb)
        .reduce((acc, b) => acc + b.count, 0);
      const needed = ingredient.count * countToCraft; // - currentCount;
      console.log("[Craft] ingredientItem", ingredientItem);
      ingredients.push({
        id_nb: ingredient.id_nb,
        needed,
        currentCount,
        info: ingredientItem,
      });
    }

    return {
      ingredients: ingredients,
      buyButtonDisabled: ingredients.every(
        (a: any) => a.currentCount >= a.needed,
      ),
      selectedItem: selectedItem,
    };
  }, [selectedItem, countToCraft, inventoryItems]);

  const onClickCraft = async () => {
    // If queue has items, process the queue
    if (craftQueue.length > 0) {
      if (isProcessingQueue) {
        // Cancel queue processing
        setIsProcessingQueue(false);
        setCurrentQueueIndex(-1);
        setQueueProgress(0);
        setCraftingItem(null);
        setPercentage(0);
      } else {
        // Start queue processing
        await processQueue();
      }
      return;
    }
    // Original single item crafting logic
    if (!selectedItem) return;
    if (craftingItem) {
      setCraftingItem(null);
      setPercentage(0);
    } else {
      let response = await craftItem(
        selectedItem.id_nb,
        chosenCraftSkill,
        countToCraft,
      );

      console.warn("[Craft] craftItem response", response);
      //getInventoryItems();
    }
  };

  // Queue system functions
  const addToQueue = (item?: CraftRecipe, count?: number) => {
    const itemToAdd = item || selectedItem;
    const countToAdd = count || countToCraft;

    if (!itemToAdd || craftQueue.length >= 10) return;

    // Always add as a new separate entry
    setCraftQueue([...craftQueue, { item: itemToAdd, count: countToAdd }]);
  };

  const removeFromQueue = (index: number) => {
    const newQueue = craftQueue.filter((_, i) => i !== index);
    setCraftQueue(newQueue);
  };

  const clearQueue = () => {
    if (!isProcessingQueue) {
      setCraftQueue([]);
    }
  };

  const calculateQueueIngredients = useMemo(() => {
    if (craftQueue.length === 0) return [];

    const combinedIngredients: {
      id_nb: string;
      needed: number;
      currentCount: number;
      info?: CraftRecipeIngredient;
    }[] = [];

    craftQueue.forEach((queueItem) => {
      queueItem.item.ingredients.forEach((ingredient) => {
        const existingIngredient = combinedIngredients.find(
          (i) => i.id_nb === ingredient.id_nb,
        );
        const neededAmount = ingredient.count * queueItem.count;

        if (existingIngredient) {
          existingIngredient.needed += neededAmount;
        } else {
          const ingredientInfo = craftRecipes?.ingredients.find(
            (i) => i.id_nb === ingredient.id_nb,
          );
          const currentCount =
            inventoryItems
              ?.filter((item) => item.id_nb === ingredient.id_nb)
              .reduce((acc, item) => acc + item.count, 0) || 0;

          combinedIngredients.push({
            id_nb: ingredient.id_nb,
            needed: neededAmount,
            currentCount,
            info: ingredientInfo,
          });
        }
      });
    });

    return combinedIngredients;
  }, [craftQueue, inventoryItems, craftRecipes]);

  const processQueue = async () => {
    if (craftQueue.length === 0 || isProcessingQueue || !playerInfo) return;

    setIsProcessingQueue(true);
    setCurrentQueueIndex(0);

    // Create a snapshot of the queue to process
    const queueSnapshot = [...craftQueue];

    let response = await craftItemQueue(queueSnapshot, chosenCraftSkill);

    if (response.error) {
      console.error("[Craft] Queue processing error", response.error);
    }

    console.error("[Craft] Queue processing completed");
    // Clear the queue after all items are processed
    setCraftQueue([]);
    setIsProcessingQueue(false);
    setCurrentQueueIndex(-1);
    setQueueProgress(0);
    setCraftingItem(null);
    setPercentage(0);
    refetchInventory();
  };

  const calculateMaxCraftable = (): number => {
    if (!selectedRecipe || !selectedItem) return 1;

    let maxCraftable = 999; // Start with the maximum allowed

    for (const ingredient of selectedRecipe.ingredients) {
      const availableCount = ingredient.currentCount;
      const requiredPerCraft =
        selectedItem.ingredients.find((ing) => ing.id_nb === ingredient.id_nb)
          ?.count || 1;

      // Calculate how many times we can craft with this ingredient
      const possibleWithThisIngredient = Math.floor(
        availableCount / requiredPerCraft,
      );

      // Take the minimum across all ingredients
      maxCraftable = Math.min(maxCraftable, possibleWithThisIngredient);
    }

    return Math.max(1, maxCraftable); // Ensure at least 1
  };

  const onClickMax = () => {
    const maxAmount = calculateMaxCraftable();
    setCountToCraft(maxAmount);
  };

  const onClickCategory = (category: CraftCategory) => {
    //setOpenedCategories([...openedCategories, category.name])
    if (openedCategories.includes(category.name)) {
      setOpenedCategories((a) => a.filter((b) => b !== category.name));
    } else {
      setOpenedCategories([...openedCategories, category.name]);
    }
  };

  const onChangeCraftSkill = async (skill: eCraftingSkill) => {
    const { error } = await changeCraftSkill(skill);
    if (error) {
      console.log("[Craft] error", error);
      return;
    }
    console.log("[Craft] Updatnig playerinfo!! changed skill");
    updatePlayerInfo();
  };
  const onSearchChange = (e: any) => {
    console.log("[Craft] onSearchChange search", e);
    setSearchTerm(e.target.value);
    const search = e.target.value.toLowerCase();
    console.log("[Craft] onSearchChange we la search for '" + search + "'");
    if (!search) {
      console.log("[Craft] onSearchChange nothin");
      setSearchItemsToShow([]);
      return;
    }

    const toShow = [];
    for (let parent of parentCraftCategories) {
      for (let category of parent.children) {
        if (category.name === "All" || category.name === "all") continue;

        console.log("[Craft] onSearchChange category", category);
        toShow.push(
          ...category.items.filter((item: any) =>
            item.name.toLowerCase().includes(search),
          ),
        );
      }
    }
    toShow.sort((a, b) => a.skill - b.skill);
    console.log("[Craft] onSearchChange toShow", toShow);
    setSearchItemsToShow(toShow);
  };

  // ── Orders state ─────────────────────────────────────────────────────────
  // browse tab
  const [ordersPlayers, setOrdersPlayers] = useState<any[]>([]);
  const [ordersListLoading, setOrdersListLoading] = useState(false);
  const [selectedOrdersPlayer, setSelectedOrdersPlayer] = useState<any | null>(
    null,
  );
  // my-orders tab
  const [myAssigned, setMyAssigned] = useState<any[]>([]);
  const [myPlaced, setMyPlaced] = useState<any[]>([]);
  const [myOrdersLoading, setMyOrdersLoading] = useState(false);
  const myOrdersRequestId = useRef(0);
  const [keepReforgeOrders, setKeepReforgeOrders] = useState<
    KeepReforgeOrder[]
  >([]);
  const [keepReforgeLoading, setKeepReforgeLoading] = useState(false);
  const [keepReforgeCrafterRewards, setKeepReforgeCrafterRewards] = useState({
    bounty: 0,
    skill: 0,
  });
  const [townOrders, setTownOrders] = useState<TownOrderNpc[]>([]);
  const [townOrdersLoading, setTownOrdersLoading] = useState(false);
  const [townOrdersResponse, setTownOrdersResponse] =
    useState<TownOrdersResponse | null>(null);
  const [focusedTownNpcId, setFocusedTownNpcId] = useState<string | null>(null);
  const [pendingTownCraft, setPendingTownCraft] =
    useState<PendingTownCraft | null>(null);
  // action loading
  const [fulfillingId, setFulfillingId] = useState<string | null>(null);
  const [cancellingId, setCancellingId] = useState<string | null>(null);
  const [startingKeepReforgeId, setStartingKeepReforgeId] = useState<
    string | null
  >(null);
  const [bidInputs, setBidInputs] = useState<Record<string, string>>({});
  const [sendingBidId, setSendingBidId] = useState<string | null>(null);
  const [myBidPrices, setMyBidPrices] = useState<Map<string, number>>(
    () => new Map(),
  );
  // Orders the player asked to re-bid on: the server still has their old bid,
  // but they want the input back, so this outranks myBidPrices until they send.
  const [changingBidIds, setChangingBidIds] = useState<Set<string>>(
    () => new Set(),
  );

  const handleSendBid = async (orderId: string) => {
    const goldStr = bidInputs[orderId] ?? "";
    const priceCopper = Math.round(parseFloat(goldStr) * 10000);
    if (!goldStr || isNaN(priceCopper) || priceCopper <= 0) return;
    setSendingBidId(orderId);
    try {
      const res = await httpPost("craft/order/requestPrice", {
        orderId,
        priceCopper,
      });
      if (res?.success) {
        setBidInputs((prev) => {
          const n = { ...prev };
          delete n[orderId];
          return n;
        });
        setChangingBidIds((prev) => {
          const next = new Set(prev);
          next.delete(String(orderId));
          return next;
        });
        // Show the bid at once, then let the refetch confirm it.
        setMyBidPrices((prev) =>
          new Map(prev).set(String(orderId), priceCopper),
        );
        void fetchMyOrders();
        // An outstanding bid is what can turn into an order to craft, so this
        // is what gets the badge poll running for a crafter with nothing else
        // of their own in flight.
        emitCraftOrdersChanged();
        // A full order is no longer listed — drop it from the board.
        if (res.status === "bids_full") fetchOrdersList();
      } else {
        toast.error(res?.error ?? "Failed to place bid");
        // Rejected because the order filled up (or vanished) — resync.
        fetchOrdersList();
      }
    } catch (e) {
      console.error("[Craft] sendBid error", e);
      toast.error("Failed to place bid");
    } finally {
      setSendingBidId(null);
    }
  };
  const [ordersTab, setOrdersTab] = useState<
    "browse" | "mine" | "town" | "keepReforge"
  >("browse");
  const [ordersSearch, setOrdersSearch] = useState("");
  const useMockCraftOrders =
    typeof window !== "undefined" &&
    new URLSearchParams(window.location.search).get("mock") === "true";
  const activeOrdersPlayers = useMockCraftOrders
    ? MOCK_BROWSE_PLAYERS
    : ordersPlayers;
  const activeMyAssigned = useMockCraftOrders
    ? MOCK_ASSIGNED_ORDERS
    : myAssigned;
  const activeMyPlaced = useMockCraftOrders ? [] : myPlaced;
  const activeKeepReforgeOrders = useMockCraftOrders
    ? MOCK_KEEP_REFORGE_ORDERS
    : keepReforgeOrders;
  const activeKeepReforgeCrafterRewards = useMockCraftOrders
    ? { bounty: 350, skill: 7 }
    : keepReforgeCrafterRewards;
  const activeTownOrders = useMockCraftOrders ? MOCK_TOWN_ORDERS : townOrders;
  const activeTownOrdersResponse = useMockCraftOrders
    ? { ...MOCK_TOWN_ORDERS_RESPONSE, npcs: MOCK_TOWN_ORDERS }
    : townOrdersResponse;

  // Browse list with own orders stripped out (by ID, handles multi-char accounts)
  const browsePlayers = useMemo(() => {
    const myOrderIds = new Set(activeMyPlaced.map((o: any) => String(o.id)));
    return activeOrdersPlayers
      .map((p: any) => ({
        ...p,
        orders: (p.orders as any[]).filter(
          (o: any) => !myOrderIds.has(String(o.id)),
        ),
      }))
      .filter((p: any) => (p.orders as any[]).length > 0);
  }, [activeOrdersPlayers, activeMyPlaced]);

  const fetchOrdersList = async () => {
    if (!playerInfo) return;
    setOrdersListLoading(true);
    try {
      const res = await httpPost("craft/order/list", {});
      const players: any[] = res?.players ?? [];
      setOrdersPlayers(players);
      // Keep selectedOrdersPlayer in sync with fresh data
      setSelectedOrdersPlayer((prev: any) => {
        if (!prev) return prev;
        return (
          players.find((p: any) => p.playerName === prev.playerName) ?? null
        );
      });
    } catch (e) {
      console.error("[Craft] fetchOrdersList error", e);
    } finally {
      setOrdersListLoading(false);
    }
  };

  const fetchMyOrders = async () => {
    if (!playerInfo) return;
    // A bid triggers its own refetch, so an older poll must not land on top of
    // it and resurrect the pre-bid state.
    const requestId = ++myOrdersRequestId.current;
    setMyOrdersLoading(true);
    try {
      const res = await getMyCraftOrders();
      if (requestId !== myOrdersRequestId.current) return;
      setMyAssigned(res?.assignedToMe ?? []);
      setMyPlaced(res?.myOpenOrders ?? []);
      setMyBidPrices(getMyBidPrices(res?.myBids));
    } catch (e) {
      console.error("[Craft] fetchMyOrders error", e);
    } finally {
      if (requestId === myOrdersRequestId.current) setMyOrdersLoading(false);
    }
  };

  const fetchKeepReforgeOrders = async () => {
    if (!playerInfo) return;
    setKeepReforgeLoading(true);
    try {
      const res = await getKeepReforgeCrafterOrders(chosenCraftSkill);
      setKeepReforgeOrders(res?.orders ?? []);
      setKeepReforgeCrafterRewards({
        bounty: Math.max(0, res?.crafterBountyReward ?? 0),
        skill: Math.max(0, res?.crafterSkillReward ?? 0),
      });
    } catch (e) {
      console.error("[Craft] fetchKeepReforgeOrders error", e);
    } finally {
      setKeepReforgeLoading(false);
    }
  };

  const fetchTownOrders = async (targetNpcId = focusedTownNpcId) => {
    if (!playerInfo) return;
    setTownOrdersLoading(true);
    try {
      const res = await getTownCraftOrders(targetNpcId, chosenCraftSkill);
      setTownOrdersResponse(res);
      setTownOrders(res?.npcs ?? []);
    } catch (e) {
      console.error("[Craft] fetchTownOrders error", e);
      setTownOrdersResponse({
        success: false,
        error: "Failed to load town orders.",
        inTown: false,
        searchRadius: 0,
        npcs: [],
      });
      setTownOrders([]);
    } finally {
      setTownOrdersLoading(false);
    }
  };

  const handleStartKeepReforge = async (orderId: string) => {
    setStartingKeepReforgeId(orderId);
    try {
      const res = await startKeepReforge(orderId);
      if (res?.success) {
        await fetchKeepReforgeOrders();
        refetchInventory();
      } else toast.error(res?.error ?? "Failed to start keep reforge");
    } catch (e) {
      console.error("[Craft] start keep reforge error", e);
      toast.error("Failed to start keep reforge");
    } finally {
      setStartingKeepReforgeId(null);
    }
  };

  const handleFulfill = async (orderId: string) => {
    setFulfillingId(orderId);
    try {
      const res = await httpPost("craft/order/fulfill", { orderId });
      if (res?.success) {
        refetchInventory();
        await fetchMyOrders();
        // One less order owed, so the active dots may be done.
        emitCraftOrdersChanged();
      } else toast.error(res?.error ?? "Failed to fulfill order");
    } catch (e) {
      console.error("[Craft] fulfill error", e);
      toast.error("Failed to fulfill order");
    } finally {
      setFulfillingId(null);
    }
  };

  const handleCancelOrder = async (orderId: string) => {
    setCancellingId(orderId);
    try {
      const res = await httpPost("craft/order/cancel", { orderId });
      if (!res?.success) {
        toast.error(getCancelOrderErrorMessage(res));
      }
      await fetchMyOrders();
      emitCraftOrdersChanged();
    } catch (e) {
      console.error("[Craft] cancel error", e);
      toast.error("Failed to cancel order");
    } finally {
      setCancellingId(null);
    }
  };

  const handleCraftOrder = (order: any) => {
    const stats = resolveItemStats(order);
    setCraftOrderModal({ order, stats: stats ?? {} });
  };

  const handleCraftTownOrder = (npc: TownOrderNpc, need: TownOrderNeed) => {
    const recipe = craftRecipes?.recipes?.find(
      (item) =>
        item.id_nb.toLowerCase() === need.recipeId.toLowerCase() ||
        item.id_nb.toLowerCase() === (need.itemId ?? "").toLowerCase(),
    );

    if (!recipe) {
      toast.error(
        `I could not find ${need.itemName} in your current recipe list.`,
      );
      return;
    }

    setSelectedItem(recipe);
    setCountToCraft(1);
    setCraftQueue([]);
    setPendingTownCraft({ npc, need });
    setShowOrdersPanel(false);

    const category = parentCraftCategories
      .flatMap((parent) => parent.children)
      .find((child) =>
        child.items.some((item: CraftRecipe) => item.id_nb === recipe.id_nb),
      );
    if (category && !openedCategories.includes(category.name)) {
      setOpenedCategories([...openedCategories, category.name]);
    }
  };

  // Initial load + polling when panel is open
  useEffect(() => {
    if (!showOrdersPanel || useMockCraftOrders) return;
    fetchOrdersList();
    fetchMyOrders();
    fetchKeepReforgeOrders();
    fetchTownOrders();
    const id = setInterval(() => {
      fetchOrdersList();
      fetchMyOrders();
      fetchKeepReforgeOrders();
      fetchTownOrders();
    }, 12000);
    return () => clearInterval(id);
  }, [showOrdersPanel, chosenCraftSkill, useMockCraftOrders]);

  useEffect(() => {
    if (!showOrdersPanel || ordersTab !== "town" || useMockCraftOrders) return;
    fetchTownOrders();
  }, [ordersTab, focusedTownNpcId, useMockCraftOrders]);

  useEffect(() => {
    if (!windowExtraData) return;

    const nextNpcId =
      windowExtraData.targetNpcId ?? windowExtraData.npcId ?? null;
    if (nextNpcId) {
      setFocusedTownNpcId(nextNpcId);
    }

    if (windowExtraData.ordersTab === "town" || windowExtraData.focusTownNpc) {
      setShowOrdersPanel(true);
      setOrdersTab("town");
      setSelectedOrdersPlayer(null);
    }
  }, [windowExtraData]);

  useEffect(() => {
    if (
      !pendingTownCraft ||
      selectedItem?.id_nb === pendingTownCraft.need.recipeId
    )
      return;

    setPendingTownCraft(null);
  }, [selectedItem, pendingTownCraft]);

  // Safely resolve itemStats regardless of whether the server sends it
  // as a parsed object, a JSON string, or under the snake_case key "item_stats".
  const resolveItemStats = (order: any) => {
    const raw = order.itemStats ?? order.item_stats ?? null;
    if (!raw) return null;
    if (typeof raw === "string") {
      try {
        return JSON.parse(raw);
      } catch {
        return null;
      }
    }
    return raw;
  };

  const priceRecipeIngredients = (recipe: any): number | null => {
    if (!recipe?.ingredients?.length) return null;
    return recipe.ingredients.reduce(
      (sum: number, ing: any) =>
        sum + (ingredientPrices[ing.id_nb?.toLowerCase()] ?? 0) * ing.count,
      0,
    );
  };

  // What the raw materials for an order cost the crafter. Gem recipes ship with
  // the client; the base item is only priceable from the recipe list of the
  // tradeskill currently selected, so the total is flagged partial otherwise.
  const getOrderMaterialCost = (order: any) => {
    const stats = resolveItemStats(order);
    let total = 0;
    let priced = 0;
    let complete = true;

    const addRecipe = (recipe: any) => {
      const cost = priceRecipeIngredients(recipe);
      if (cost == null) complete = false;
      else {
        total += cost;
        priced++;
      }
    };

    const baseIdNb =
      stats?.armor?.itemIdNb ??
      stats?.armor?.item_id_nb ??
      stats?.craftedItem?.itemIdNb ??
      stats?.craftedItem?.item_id_nb ??
      null;
    if (baseIdNb) {
      addRecipe(
        craftRecipes?.recipes?.find(
          (r) => r.id_nb.toLowerCase() === baseIdNb.toLowerCase(),
        ),
      );
    }

    for (const gem of stats?.gems ?? []) {
      const gemIdNb = gem.itemIdNb ?? gem.item_id_nb ?? null;
      addRecipe(gemIdNb ? SC_RECIPE_MAP[gemIdNb.toLowerCase()] : null);
    }

    return { total, priced, complete };
  };

  const getKeepReforgeRewardLabel = (order: KeepReforgeOrder) => {
    const rewards: string[] = [];
    if (activeKeepReforgeCrafterRewards.skill > 0) {
      rewards.push(
        `+${activeKeepReforgeCrafterRewards.skill} ${order.requiredCraftSkillName}`,
      );
    }
    if (activeKeepReforgeCrafterRewards.bounty > 0 && !order.isMine) {
      rewards.push(`${activeKeepReforgeCrafterRewards.bounty} BP`);
    }
    return rewards.join(" + ");
  };

  if (!playerInfo) return <div></div>;
  if (!showOrdersPanel && parentCraftCategories?.length === 0) {
    return <div></div>;
  }

  const totalIngredientsPrice = selectedRecipe?.ingredients
    .filter((a) => a.needed > a.currentCount)
    .reduce(
      (acc, a) => acc + (a.info?.price || 0) * (a.needed - a.currentCount),
      0,
    );

  // Cost of the missing ingredients that "Buy Missing" would actually purchase
  // (the queue's combined ingredients when a queue exists, otherwise the
  // selected recipe's missing ingredients shown as "Total").
  const buyMissingTotalPrice =
    craftQueue.length > 0
      ? calculateQueueIngredients
          .filter((ing) => ing.needed > ing.currentCount)
          .reduce(
            (acc, ing) =>
              acc + (ing.info?.price || 0) * (ing.needed - ing.currentCount),
            0,
          )
      : totalIngredientsPrice || 0;

  const cannotAffordBuy =
    typeof playerInfo?.playerMoney === "number" &&
    playerInfo.playerMoney < buyMissingTotalPrice;

  // Cost of the full ingredient set that "Buy full set" would purchase
  // (every ingredient at its full needed count, regardless of what's owned).
  const buyFullTotalPrice =
    craftQueue.length > 0
      ? calculateQueueIngredients
          .filter((ing) => ing.needed > 0)
          .reduce((acc, ing) => acc + (ing.info?.price || 0) * ing.needed, 0)
      : selectedRecipe?.ingredients.reduce(
          (acc, a) => acc + (a.info?.price || 0) * a.needed,
          0,
        ) || 0;

  const cannotAffordFullSet =
    typeof playerInfo?.playerMoney === "number" &&
    playerInfo.playerMoney < buyFullTotalPrice;

  const isBuyButtonDisabled =
    (craftQueue.length > 0
      ? calculateQueueIngredients.every((ing) => ing.currentCount >= ing.needed)
      : selectedRecipe?.buyButtonDisabled) || cannotAffordBuy;

  const visibleBrowsePlayers = browsePlayers.filter(
    (p: any) =>
      !ordersSearch ||
      (p.playerName as string)
        .toLowerCase()
        .includes(ordersSearch.toLowerCase()),
  );
  const openOrderCount = browsePlayers.reduce(
    (sum: number, player: any) => sum + ((player.orders as any[])?.length ?? 0),
    0,
  );
  const townNeedCount = activeTownOrders.reduce(
    (sum: number, npc) => sum + npc.needs.length,
    0,
  );
  const orderBoardTitle =
    ordersTab === "browse"
      ? "Browse Orders"
      : ordersTab === "mine"
        ? "Accepted Orders"
        : ordersTab === "town"
          ? activeTownOrdersResponse?.inTown
            ? activeTownOrdersResponse?.townName || "Town Orders"
            : "Town Orders"
          : "Keep Reforging";
  const orderBoardSubtitle =
    ordersTab === "browse"
      ? selectedOrdersPlayer
        ? `${(selectedOrdersPlayer.orders as any[])?.length ?? 0} open order${
            ((selectedOrdersPlayer.orders as any[])?.length ?? 0) === 1
              ? ""
              : "s"
          } for this crafter`
        : `${openOrderCount} open order${openOrderCount === 1 ? "" : "s"} across ${
            browsePlayers.length
          } player${browsePlayers.length === 1 ? "" : "s"}`
      : ordersTab === "mine"
        ? `${activeMyAssigned.length} accepted order${
            activeMyAssigned.length === 1 ? "" : "s"
          }`
        : ordersTab === "town"
          ? `Nearby requests for ${getCraftSkillName(chosenCraftSkill)}`
          : `${activeKeepReforgeOrders.length} keep reforge order${
              activeKeepReforgeOrders.length === 1 ? "" : "s"
            }`;
  const refreshOrders = () => {
    if (useMockCraftOrders) return;
    fetchOrdersList();
    fetchMyOrders();
    fetchKeepReforgeOrders();
    fetchTownOrders();
  };

  return (
    <div
      className="w-full h-full"
      id={chosenCraftSkill.toString() ?? "nocraftmm"}
    >
      {chosenCraftSkill == eCraftingSkill.BasicCrafting && (
        <div className="flex h-full w-full items-start px-[12px] pt-[72px]">
          <BTPanel
            variant="embedded"
            className="flex h-[368px] w-full flex-col"
          >
            <BTHeaderBar
              data-tauri-drag-region
              surface="transparent"
              className="px-[10px]"
            >
              <Tooltip
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                getTooltipContainer={() => document.body}
                overlay={
                  <div className="px-2 py-1 bg-black text-white">
                    Click to refresh your items
                  </div>
                }
              >
                <BTHeaderButton
                  type="button"
                  className="text-base"
                  onClick={() => {
                    console.log("[Craft] onClickCraft refetchInventory");
                    refetchManualCraftCategories();
                    refetchInventory();
                  }}
                >
                  Craft
                </BTHeaderButton>
              </Tooltip>
              <div className="flex items-center gap-[8px]">
                <Menu as="div" className="relative inline-block text-left">
                  <MenuButton as={BTMenuButton} surface="ghost">
                    <div>{getCraftSkillName(chosenCraftSkill)}</div>
                    <span className="text-[13px] text-neutral-400">v</span>
                  </MenuButton>
                  <MenuItems
                    as={BTMenuItems}
                    surface="flat"
                    transition
                    className="absolute left-0 mt-2 w-40 origin-top-left p-1"
                  >
                    {craftSkills.map((skill: any, key) => (
                      <MenuItem key={`${key}-${skill.name}`}>
                        {({}) => (
                          <BTMenuItemButton
                            onClick={() => setChosenCraftSkill(skill.value)}
                          >
                            {skill.name}
                          </BTMenuItemButton>
                        )}
                      </MenuItem>
                    ))}
                  </MenuItems>
                </Menu>

                <BTProgressBar
                  percent={
                    (getCraftSkill(playerInfo, chosenCraftSkill) / 1100) * 100
                  }
                  label={`${getCraftSkill(playerInfo, chosenCraftSkill)}/1100`}
                  surface="embedded"
                  className="h-[18px] w-[86px] text-center text-[13px] leading-[18px]"
                />
              </div>
            </BTHeaderBar>

            <div className="min-h-0 flex-1 px-[10px] pb-[10px] pt-[8px]">
              <BTSectionLabel className="mb-[8px] text-left text-base">
                Select a Tradeskill
              </BTSectionLabel>
              <BTContentWell surface="embedded">
                {[
                  {
                    skill: eCraftingSkill.Alchemy,
                    label: "Alchemy",
                    icon: "/client/alchemy.webp",
                  },
                  {
                    skill: eCraftingSkill.ArmorCrafting,
                    label: "Armorcraft",
                    icon: "/client/armorcraft.webp",
                  },
                  {
                    skill: eCraftingSkill.Fletching,
                    label: "Fletching",
                    icon: "/client/fletching.webp",
                  },
                  {
                    skill: eCraftingSkill.SpellCrafting,
                    label: "Spellcrafting",
                    icon: "/client/spellcrafting.webp",
                  },
                  {
                    skill: eCraftingSkill.Tailoring,
                    label: "Tailoring",
                    icon: "/client/tailoring.webp",
                  },
                  {
                    skill: eCraftingSkill.WeaponCrafting,
                    label: "Weaponcraft",
                    icon: "/client/weaponcraft.webp",
                  },
                ].map((option) => (
                  <BTListRowButton
                    key={option.label}
                    onClick={() => onChangeCraftSkill(option.skill)}
                    surface="embedded"
                    className="h-[42px]"
                  >
                    <img src={option.icon} className="h-8 w-8" />
                    <BTText as="div" bold size="text-sm" tone="default">
                      {option.label}
                    </BTText>
                  </BTListRowButton>
                ))}
              </BTContentWell>
            </div>
          </BTPanel>
        </div>
      )}
      {chosenCraftSkill !== eCraftingSkill.BasicCrafting && (
        <div
          className={`flex h-full w-full flex-row px-[0px] pt-[6px] ${
            showOrdersPanel ? "" : "gap-[8px]"
          }`}
        >
          {/* LEFT PANEL: Search + recipe list */}
          {!showOrdersPanel && (
            <BTPanel
              variant="embedded"
              className="flex h-full w-[350px] shrink-0 flex-col overflow-hidden"
            >
              <BTSearchField
                containerClassName="mb-[6px] mt-[5px] shrink-0"
                placeholder="Search for an item"
                value={searchTerm}
                onChange={(e) => onSearchChange(e)}
              />
              <BTContentWell
                surface="embedded"
                className="flex-1 overflow-hidden bg-black/20 py-2 px-0"
              >
                <div className="h-full overflow-y-auto pr-[2px]">
                  {searchItemsToShow.length > 0 &&
                    searchItemsToShow.map((item: any) => (
                      <CraftItemButton
                        key={"searchitem" + item.id_nb}
                        item={item}
                        playerInfo={playerInfo}
                        chosenCraftSkill={chosenCraftSkill}
                        selectedItem={selectedItem}
                        onSelect={setSelectedItem}
                        onAddToQueue={addToQueue}
                      />
                    ))}
                  {searchItemsToShow.length === 0 &&
                    parentCraftCategories.map(
                      (parent: ParentCraftCategory, key) =>
                        parent.children.map((category: CraftCategory) => (
                          <div key={`${key}-${category.name}`}>
                            <BTListRowButton
                              type="button"
                              compact
                              surface="embedded"
                              className="min-h-[32px] h-[32px] px-[14px] py-[8px] text-[#f2e6c9] hover:bg-black/35"
                              onClick={() => onClickCategory(category)}
                            >
                              <BTChip
                                surface="flat"
                                tone="soft"
                                className="relative h-[20px] w-[20px] f items-center justify-center  bg-black/45 px-0 py-0 leading-none tfext-[#ddb76c]"
                              >
                                {/*<span className="middleT gold mt-[-4px] text-[25px] ysabeauBold">{openedCategories.includes(category.name)
                                  ? "-"
                                  : "+"}</span>*/}
                                {!openedCategories.includes(category.name) ? (
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={1.5}
                                    stroke="currentColor"
                                    className="size-4"
                                  >
                                    <path
                                      strokeLinecap="round"
                                      strokeLinejoin="round"
                                      d="m19.5 8.25-7.5 7.5-7.5-7.5"
                                    />
                                  </svg>
                                ) : (
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={1.5}
                                    stroke="currentColor"
                                    className="size-4"
                                  >
                                    <path
                                      strokeLinecap="round"
                                      strokeLinejoin="round"
                                      d="m4.5 15.75 7.5-7.5 7.5 7.5"
                                    />
                                  </svg>
                                )}
                              </BTChip>
                              <BTText size="text-sm" tone="default" truncate>
                                {category.name}
                              </BTText>
                            </BTListRowButton>
                            {openedCategories.includes(category.name) &&
                              category.items.map((item: CraftRecipe) => (
                                <div className="pl-[8px]">
                                  <CraftItemButton
                                    key={item.id_nb}
                                    item={item}
                                    playerInfo={playerInfo}
                                    chosenCraftSkill={chosenCraftSkill}
                                    selectedItem={selectedItem}
                                    onSelect={setSelectedItem}
                                    onAddToQueue={addToQueue}
                                    categoryName={category.name}
                                  />
                                </div>
                              ))}
                          </div>
                        )),
                    )}
                </div>
              </BTContentWell>
            </BTPanel>
          )}

          {/* RIGHT PANEL: Item details, ingredients, or orders */}
          <BTPanel
            variant="embedded"
            className="relative flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden text-left"
          >
            {/* ── Orders panel ─────────────────────────────────────────── */}
            {showOrdersPanel && (
              <div className="relative flex min-h-0 w-full flex-1 flex-col overflow-hidden">
                {/* ── Tab bar + refresh (always visible) ── */}
                <BTTabsN
                  bare
                  fill
                  className="craft-order-tabs ml-[5px] shrink-0"
                  value={ordersTab}
                  onValueChange={(tab) => {
                    setOrdersTab(
                      tab as "browse" | "mine" | "town" | "keepReforge",
                    );
                    setSelectedOrdersPlayer(null);
                  }}
                  tabs={[
                    { value: "browse", label: "Browse" },
                    {
                      value: "mine",
                      label: "Accepted",
                      badgeActive: activeMyAssigned.length > 0,
                      title:
                        activeMyAssigned.length > 0
                          ? "Accepted — orders waiting to be crafted"
                          : undefined,
                    },
                    { value: "town", label: "Town Orders" },
                    { value: "keepReforge", label: "Keep Reforging" },
                  ]}
                  leadingAction={
                    ordersTab === "browse" && selectedOrdersPlayer ? (
                      <BTTextButton
                        variant="toolbar"
                        height={24}
                        onClick={() => setSelectedOrdersPlayer(null)}
                      >
                        Back
                      </BTTextButton>
                    ) : undefined
                  }
                  trailingAction={
                    <div className="flex items-center gap-1.5">
                      <BTIconTextButton
                        height={26}
                        icon={<FaClipboardList aria-hidden="true" />}
                        onClick={() => openTemplateBuilder("my_orders")}
                        title="My Orders"
                      >
                        My Orders
                      </BTIconTextButton>
                      <BTIconTextButton
                        height={26}
                        icon={<FaPlus aria-hidden="true" />}
                        onClick={() => setShowNewOrderModal(true)}
                        title="New Order"
                      >
                        New Order
                      </BTIconTextButton>
                      <BTIconTextButton
                        height={26}
                        icon={<FaSyncAlt aria-hidden="true" />}
                        onClick={refreshOrders}
                        title="Refresh"
                      >
                        Refresh
                      </BTIconTextButton>
                    </div>
                  }
                />
                <div className="craft-order-board-surface flex min-h-0 flex-1 flex-col overflow-hidden">
                  <div className="craft-order-board-toolbar shrink-0">
                    <div className="min-w-0 flex-1 text-left">
                      <BTText
                        as="div"
                        bold
                        size="text-base"
                        tone="default"
                        truncate
                      >
                        {selectedOrdersPlayer?.playerName ?? orderBoardTitle}
                      </BTText>
                      <BTText
                        as="div"
                        size="text-sm"
                        tone="subtle"
                        truncate
                        className="mt-[2px] leading-[16px]"
                      >
                        {orderBoardSubtitle}
                      </BTText>
                    </div>
                    {ordersTab === "browse" && !selectedOrdersPlayer && (
                      <BTTextField
                        type="text"
                        placeholder="Search player..."
                        value={ordersSearch}
                        surface="flat"
                        onChange={(e) => setOrdersSearch(e.target.value)}
                        className="h-[26px] w-[220px] shrink-0 px-[8px] py-0 text-[13px]"
                      />
                    )}
                    <div className="flex shrink-0 items-center gap-[5px]">
                      <BTChip
                        surface="flat"
                        tone="highlight"
                        className="h-[22px] px-[7px] text-[13px]"
                      >
                        Open {openOrderCount}
                      </BTChip>
                      {ordersTab !== "town" && (
                        <BTChip
                          surface="flat"
                          tone="soft"
                          className="h-[22px] px-[7px] text-[13px]"
                        >
                          Accepted {activeMyAssigned.length}
                        </BTChip>
                      )}
                      <BTChip
                        surface="flat"
                        tone="soft"
                        className="h-[22px] px-[7px] text-[13px]"
                      >
                        Town {townNeedCount}
                      </BTChip>
                    </div>
                  </div>

                  {/* ── Browse: player list ── */}
                  {ordersTab === "browse" && !selectedOrdersPlayer && (
                    <div className="flex-1 flex flex-col overflow-hidden min-h-0 w-full">
                      <div className="flex-1 overflow-y-auto min-h-0 px-1 pb-2">
                        {ordersListLoading &&
                          activeOrdersPlayers.length === 0 && (
                            <BTEmptyState className="h-16">
                              Loading…
                            </BTEmptyState>
                          )}
                        {!ordersListLoading &&
                          visibleBrowsePlayers.length === 0 && (
                            <BTEmptyState className="h-16">
                              No open orders for your realm.
                            </BTEmptyState>
                          )}
                        {visibleBrowsePlayers.map((p: any) => {
                          const armorCount = (p.orders as any[]).filter(
                            (o: any) => resolveItemStats(o)?.armor,
                          ).length;
                          const scCount = (p.orders as any[]).reduce(
                            (s: number, o: any) =>
                              s + (resolveItemStats(o)?.gems?.length || 0),
                            0,
                          );
                          const orderCount = (p.orders as any[]).length;
                          return (
                            <BTListRowButton
                              key={p.playerName}
                              surface="flat"
                              className="craft-order-player-row mb-[5px] px-[10px] py-[8px]"
                              onClick={() => setSelectedOrdersPlayer(p)}
                            >
                              <div className="flex-1 min-w-0">
                                <BTText
                                  as="div"
                                  bold
                                  size="text-base"
                                  tone="white"
                                  className="leading-[18px]"
                                >
                                  {p.playerName}
                                </BTText>
                                <BTText
                                  as="div"
                                  size="text-sm"
                                  tone="muted"
                                  className="mt-0.5 leading-[16px]"
                                >
                                  {orderCount} order
                                  {orderCount !== 1 ? "s" : ""}
                                  {armorCount > 0 && (
                                    <span className="ml-1">
                                      · {armorCount} Armor
                                    </span>
                                  )}
                                  {scCount > 0 && (
                                    <span className="ml-1">
                                      · {scCount} Spellcrafting
                                    </span>
                                  )}
                                </BTText>
                              </div>
                              <div className="flex shrink-0 items-center gap-[6px] text-[13px] text-neutral-400">
                                <BTChip
                                  surface="flat"
                                  tone="highlight"
                                  className="h-[20px] px-[6px]"
                                >
                                  {orderCount} open
                                </BTChip>
                                <BTText
                                  bold
                                  size="text-sm"
                                  tone="gold"
                                  className="leading-[16px]"
                                >
                                  View
                                </BTText>
                              </div>
                            </BTListRowButton>
                          );
                        })}
                      </div>
                    </div>
                  )}

                  {/* ── Browse: player detail (orders page) ── */}
                  {ordersTab === "browse" && selectedOrdersPlayer && (
                    <div className="craft-order-card-grid flex-1 overflow-y-auto min-h-0 px-1 pb-2 pt-1">
                      {(selectedOrdersPlayer.orders as any[]).map(
                        (order: any) => {
                          const stats = resolveItemStats(order);
                          const gems: any[] = stats?.gems ?? [];
                          const armor = stats?.armor;
                          const displayName =
                            armor?.itemName ??
                            order.itemName ??
                            order.item_name ??
                            order.itemIdNb ??
                            order.item_id_nb ??
                            "";
                          const minQ = armor?.minQuality ?? null;
                          const materialCost = getOrderMaterialCost(order);
                          return (
                            <BTDataCard key={order.id} className="mx-2 mb-2">
                              {/* Order header */}
                              <BTDataCardHeader>
                                <div className="flex-1 min-w-0 pr-2">
                                  <BTText
                                    as="div"
                                    bold
                                    size="text-base"
                                    tone="default"
                                    className="leading-[18px]"
                                  >
                                    {displayName}
                                    {minQ ? (
                                      <BTText
                                        size="text-base"
                                        tone="muted"
                                        className="ml-1"
                                      >
                                        min {minQ}%
                                      </BTText>
                                    ) : null}
                                  </BTText>
                                </div>
                              </BTDataCardHeader>
                              {/* Gems */}
                              {gems.length > 0 && (
                                <div className="px-3 pt-1.5 pb-1 space-y-1">
                                  {gems.map((g: any, i: number) => {
                                    const gemName =
                                      g.itemName ??
                                      g.item_name ??
                                      g.name ??
                                      `Gem ${i + 1}`;
                                    const gemIdNb =
                                      g.itemIdNb ?? g.item_id_nb ?? "";
                                    const model =
                                      SC_MODEL_MAP[gemIdNb.toLowerCase()];
                                    return (
                                      <div
                                        key={i}
                                        className="flex items-center gap-1.5"
                                      >
                                        {model ? (
                                          <div
                                            style={{
                                              background: getItemImageUrl2(
                                                model,
                                                0.75,
                                                iconVersion,
                                              ),
                                              flexShrink: 0,
                                            }}
                                            className="w-6 h-6"
                                          />
                                        ) : (
                                          <svg
                                            xmlns="http://www.w3.org/2000/svg"
                                            fill="none"
                                            viewBox="0 0 24 24"
                                            strokeWidth={1.5}
                                            stroke="currentColor"
                                            className="w-5 h-5 flex-shrink-0 text-purple-400 opacity-50"
                                          >
                                            <path
                                              strokeLinecap="round"
                                              strokeLinejoin="round"
                                              d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                                            />
                                          </svg>
                                        )}
                                        <BTText
                                          as="div"
                                          size="text-base"
                                          tone="muted"
                                          className="leading-[18px]"
                                        >
                                          {gemName}
                                        </BTText>
                                      </div>
                                    );
                                  })}
                                </div>
                              )}
                              {(materialCost.priced > 0 ||
                                !materialCost.complete) && (
                                <div className="flex items-center justify-end gap-1.5 px-3 pt-1">
                                  <BTText
                                    size="text-sm"
                                    tone="subtle"
                                    title={
                                      materialCost.complete
                                        ? undefined
                                        : MATERIAL_COST_PARTIAL_HINT
                                    }
                                  >
                                    {materialCost.complete
                                      ? "Materials"
                                      : materialCost.priced > 0
                                        ? "Materials (partial)"
                                        : "Materials unknown"}
                                  </BTText>
                                  {materialCost.priced > 0 && (
                                    <DAoCGold
                                      price={materialCost.total}
                                      small
                                    />
                                  )}
                                </div>
                              )}
                              {/* Place / change bid */}
                              <div className="px-3 pb-2 pt-1 flex items-center gap-2 justify-end">
                                {myBidPrices.has(String(order.id)) &&
                                !changingBidIds.has(String(order.id)) ? (
                                  <>
                                    <div className="flex items-center gap-1.5 text-emerald-400">
                                      <svg
                                        xmlns="http://www.w3.org/2000/svg"
                                        fill="none"
                                        viewBox="0 0 24 24"
                                        strokeWidth={2.5}
                                        stroke="currentColor"
                                        className="w-4 h-4 flex-shrink-0"
                                      >
                                        <path
                                          strokeLinecap="round"
                                          strokeLinejoin="round"
                                          d="M5 13l4 4L19 7"
                                        />
                                      </svg>
                                      <BTText bold size="text-sm">
                                        Bid placed
                                      </BTText>
                                    </div>
                                    <DAoCGold
                                      price={
                                        myBidPrices.get(String(order.id)) ?? 0
                                      }
                                      small
                                    />
                                    <BTTextButton
                                      variant="toolbar"
                                      height={26}
                                      onClick={() =>
                                        setChangingBidIds((prev) =>
                                          new Set(prev).add(String(order.id)),
                                        )
                                      }
                                    >
                                      Change bid
                                    </BTTextButton>
                                  </>
                                ) : (
                                  <>
                                    <img
                                      src="/client/gold.webp"
                                      className="w-[14px] h-[10px] flex-shrink-0"
                                    />
                                    <BTTextField
                                      type="number"
                                      min="0"
                                      step="0.01"
                                      placeholder="Gold amount…"
                                      value={bidInputs[order.id] ?? ""}
                                      surface="flat"
                                      onChange={(e) =>
                                        setBidInputs((prev) => ({
                                          ...prev,
                                          [order.id]: e.target.value,
                                        }))
                                      }
                                      className="h-[26px] w-24 px-[8px] py-0 text-[13px]"
                                    />
                                    <BTTextButton
                                      variant="toolbar"
                                      height={26}
                                      disabled={
                                        sendingBidId === order.id ||
                                        !bidInputs[order.id] ||
                                        parseFloat(
                                          bidInputs[order.id] ?? "0",
                                        ) <= 0
                                      }
                                      onClick={() => handleSendBid(order.id)}
                                    >
                                      {sendingBidId === order.id
                                        ? "Sending…"
                                        : "Bid"}
                                    </BTTextButton>
                                  </>
                                )}
                              </div>
                            </BTDataCard>
                          );
                        },
                      )}
                    </div>
                  )}

                  {/* Town Orders tab */}
                  {ordersTab === "town" && (
                    <div className="craft-town-board flex min-h-0 flex-1 flex-col overflow-hidden px-2 pb-2 pt-2">
                      {townOrdersLoading && activeTownOrders.length === 0 && (
                        <BTEmptyState className="h-full">
                          Loading...
                        </BTEmptyState>
                      )}
                      {!townOrdersLoading &&
                        activeTownOrders.length === 0 &&
                        activeTownOrdersResponse?.highCraftReferralMessage && (
                          <div className="flex min-h-0 flex-1 items-center justify-center px-12 text-center">
                            <BTText
                              as="div"
                              size="text-sm"
                              className="border border-[#8b6b2a]/70 bg-[#140f05]/95 px-6 py-5 leading-6 text-[#f0cf62]"
                            >
                              {
                                activeTownOrdersResponse.highCraftReferralMessage
                              }
                            </BTText>
                          </div>
                        )}
                      {!townOrdersLoading &&
                        activeTownOrders.length === 0 &&
                        !activeTownOrdersResponse?.highCraftReferralMessage && (
                          <BTEmptyState className="h-full px-8 text-center">
                            {activeTownOrdersResponse?.inTown
                              ? "No one nearby needs this craft. Try a different town."
                              : "Town orders are posted by NPCs inside towns. Try a nearby town."}
                          </BTEmptyState>
                        )}
                      {activeTownOrders.length > 0 && (
                        <div className="craft-town-scroll min-h-0 flex-1 overflow-y-auto pr-1">
                          {activeTownOrders.map((npc, npcIndex) => (
                            <BTDataCard
                              key={npc.npcId}
                              className={`craft-town-npc-card mb-2 ${npc.isFocused ? "is-focused" : ""}`}
                            >
                              <BTDataCardHeader className="craft-town-npc-header items-center gap-3">
                                <div className="craft-town-npc-mark">
                                  {npcIndex + 1}
                                </div>
                                <div className="min-w-0 flex-1">
                                  <BTText
                                    as="div"
                                    bold
                                    size="text-base"
                                    tone="default"
                                    truncate
                                  >
                                    {npc.npcName}
                                  </BTText>
                                  <BTText
                                    as="div"
                                    size="text-sm"
                                    tone="subtle"
                                    truncate
                                    className="mt-[2px]"
                                  >
                                    {npc.guildName ? `${npc.guildName} · ` : ""}
                                    level {npc.level} · {npc.distance} units
                                    away
                                  </BTText>
                                </div>
                                <BTChip
                                  surface="flat"
                                  tone={npc.isFocused ? "highlight" : "soft"}
                                  className="h-[24px] shrink-0 px-2 text-[13px]"
                                >
                                  {npc.needs.length} need
                                  {npc.needs.length === 1 ? "" : "s"}
                                </BTChip>
                              </BTDataCardHeader>
                              <div className="craft-town-needs">
                                {npc.needs.map((need) => (
                                  <div
                                    key={need.orderId}
                                    className="craft-town-need-row"
                                  >
                                    <BTItemSlot
                                      background={getItemImageUrl2(
                                        need.model,
                                        1,
                                        iconVersion,
                                      )}
                                      size={32}
                                      surface="flat"
                                      className="craft-town-item-slot shrink-0 overflow-hidden"
                                    />
                                    <div className="min-w-0 flex-1">
                                      <BTText
                                        as="div"
                                        bold
                                        size="text-sm"
                                        tone="default"
                                        truncate
                                        className="leading-[17px]"
                                      >
                                        {need.itemName}
                                      </BTText>
                                      <BTText
                                        as="div"
                                        size="text-sm"
                                        tone="subtle"
                                        truncate
                                      >
                                        {need.recipeCraftLevel}+ · item level{" "}
                                        {need.minimumItemLevel}+
                                      </BTText>
                                    </div>
                                    <div className="craft-town-reward shrink-0 text-right leading-[16px]">
                                      <BTText
                                        as="div"
                                        size="text-sm"
                                        className="text-[#d7c06a]"
                                      >
                                        Reward {need.rewardText}
                                      </BTText>
                                      <BTText
                                        as="div"
                                        size="text-sm"
                                        tone="subtle"
                                      >
                                        +{need.craftPointReward} Craft pts
                                      </BTText>
                                    </div>
                                    <BTTextButton
                                      variant="primary"
                                      className="craft-town-craft-button"
                                      onClick={() =>
                                        handleCraftTownOrder(npc, need)
                                      }
                                    >
                                      Craft
                                    </BTTextButton>
                                  </div>
                                ))}
                              </div>
                            </BTDataCard>
                          ))}
                        </div>
                      )}
                    </div>
                  )}

                  {/* Keep Reforging tab */}
                  {ordersTab === "keepReforge" && (
                    <div className="craft-order-card-grid flex-1 overflow-y-auto min-h-0 px-1 pb-2 pt-1">
                      {keepReforgeLoading &&
                        activeKeepReforgeOrders.length === 0 && (
                          <BTEmptyState className="h-16">
                            Loading...
                          </BTEmptyState>
                        )}
                      {!keepReforgeLoading &&
                        activeKeepReforgeOrders.length === 0 && (
                          <BTEmptyState className="h-16 px-4">
                            No keep reforge orders need this craft.
                          </BTEmptyState>
                        )}
                      {activeKeepReforgeOrders.map((order) => {
                        const requiredSkillValue = Math.max(
                          1,
                          order.itemLevel * 20,
                        );
                        const rewardLabel = getKeepReforgeRewardLabel(order);
                        return (
                          <BTDataCard key={order.orderId} className="mx-1 mb-2">
                            <BTDataCardHeader className="gap-2 pb-2">
                              <div
                                style={{
                                  background: getItemImageUrl2(
                                    order.itemModel,
                                    0.75,
                                    iconVersion,
                                  ),
                                }}
                                className="w-6 h-6 shrink-0"
                              />
                              <div className="flex-1 min-w-0">
                                <BTText
                                  as="div"
                                  bold
                                  size="text-sm"
                                  tone="default"
                                  truncate
                                >
                                  {order.itemName}
                                </BTText>
                                <BTText
                                  as="div"
                                  size="text-sm"
                                  tone="subtle"
                                  className="mt-0.5"
                                >
                                  for {order.ownerName}
                                </BTText>
                              </div>
                              {order.canStart && (
                                <BTTextButton
                                  variant="toolbar"
                                  disabled={
                                    startingKeepReforgeId === order.orderId
                                  }
                                  onClick={() =>
                                    handleStartKeepReforge(order.orderId)
                                  }
                                >
                                  {startingKeepReforgeId === order.orderId
                                    ? "Starting..."
                                    : "Start"}
                                </BTTextButton>
                              )}
                            </BTDataCardHeader>
                            <div className="px-3 py-2 space-y-1 text-sm">
                              <div className="flex items-start justify-between gap-3">
                                <BTText size="text-sm" tone="subtle">
                                  Keep
                                </BTText>
                                <BTText
                                  size="text-sm"
                                  tone="muted"
                                  className="text-right"
                                >
                                  {order.keepName}
                                </BTText>
                              </div>
                              <div className="flex items-start justify-between gap-3">
                                <BTText size="text-sm" tone="subtle">
                                  Craft
                                </BTText>
                                <BTText
                                  size="text-sm"
                                  tone="muted"
                                  className="text-right"
                                >
                                  {order.requiredCraftSkillName}{" "}
                                  {requiredSkillValue}
                                </BTText>
                              </div>
                              {rewardLabel && (
                                <div className="flex items-start justify-between gap-3">
                                  <BTText size="text-sm" tone="subtle">
                                    Reward
                                  </BTText>
                                  <BTText
                                    size="text-sm"
                                    className="text-right text-[#d7c06a]"
                                  >
                                    {rewardLabel}
                                  </BTText>
                                </div>
                              )}
                              <div className="flex items-start justify-between gap-3">
                                <BTText size="text-sm" tone="subtle">
                                  Status
                                </BTText>
                                <BTText
                                  size="text-sm"
                                  tone="muted"
                                  className="text-right"
                                >
                                  {order.statusName || "Awaiting crafter"}
                                </BTText>
                              </div>
                            </div>
                          </BTDataCard>
                        );
                      })}
                    </div>
                  )}

                  {/* Accepted Orders tab */}
                  {ordersTab === "mine" && (
                    <div className="craft-order-card-grid flex-1 overflow-y-auto min-h-0 px-1 pb-2">
                      {myOrdersLoading && activeMyAssigned.length === 0 && (
                        <BTEmptyState className="h-16">Loading…</BTEmptyState>
                      )}
                      {!myOrdersLoading && activeMyAssigned.length === 0 && (
                        <BTEmptyState className="h-16">
                          No accepted orders.
                        </BTEmptyState>
                      )}
                      {activeMyAssigned.map((order: any) => {
                        const stats = resolveItemStats(order);
                        const gems: any[] = stats?.gems ?? [];
                        const armor = stats?.armor;
                        const displayName =
                          armor?.itemName ??
                          order.itemName ??
                          order.item_name ??
                          order.itemIdNb ??
                          order.item_id_nb ??
                          "";
                        const minQ = armor?.minQuality ?? null;
                        const cancelState = getAssignedOrderCancelState(order);
                        return (
                          <BTDataCard key={order.id} className="mx-1 mt-2">
                            <BTDataCardHeader className="pb-1">
                              <div className="flex-1 min-w-0 pr-2">
                                <BTText
                                  as="div"
                                  bold
                                  size="text-sm"
                                  tone="default"
                                >
                                  {displayName}
                                  {minQ ? (
                                    <BTText
                                      size="text-sm"
                                      tone="muted"
                                      className="ml-1"
                                    >
                                      min {minQ}%
                                    </BTText>
                                  ) : null}
                                </BTText>
                                <BTText
                                  as="div"
                                  size="text-sm"
                                  tone="subtle"
                                  className="mt-0.5"
                                >
                                  for {order.ordererName ?? order.orderer_name}
                                </BTText>
                              </div>
                              {(order.totalEscrowed ??
                                order.total_escrowed ??
                                0) > 0 && (
                                <div className="flex flex-col items-end gap-0.5 shrink-0">
                                  <BTText as="div" size="text-sm" tone="subtle">
                                    You earn
                                  </BTText>
                                  <DAoCGold
                                    price={
                                      order.totalEscrowed ??
                                      order.total_escrowed
                                    }
                                  />
                                </div>
                              )}
                            </BTDataCardHeader>
                            {gems.length > 0 && (
                              <div className="px-3 pt-1.5 pb-1 space-y-1">
                                {gems.map((g: any, i: number) => {
                                  const gemName =
                                    g.itemName ??
                                    g.item_name ??
                                    g.name ??
                                    `Gem ${i + 1}`;
                                  const gemIdNb =
                                    g.itemIdNb ?? g.item_id_nb ?? "";
                                  const model =
                                    SC_MODEL_MAP[gemIdNb.toLowerCase()];
                                  return (
                                    <div
                                      key={i}
                                      className="flex items-center gap-1.5"
                                    >
                                      {model ? (
                                        <div
                                          style={{
                                            background: getItemImageUrl2(
                                              model,
                                              0.75,
                                              iconVersion,
                                            ),
                                            flexShrink: 0,
                                          }}
                                          className="w-6 h-6"
                                        />
                                      ) : (
                                        <svg
                                          xmlns="http://www.w3.org/2000/svg"
                                          fill="none"
                                          viewBox="0 0 24 24"
                                          strokeWidth={1.5}
                                          stroke="currentColor"
                                          className="w-5 h-5 flex-shrink-0 text-purple-400 opacity-50"
                                        >
                                          <path
                                            strokeLinecap="round"
                                            strokeLinejoin="round"
                                            d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                                          />
                                        </svg>
                                      )}
                                      <BTText
                                        as="div"
                                        size="text-sm"
                                        tone="muted"
                                      >
                                        {gemName}
                                      </BTText>
                                    </div>
                                  );
                                })}
                              </div>
                            )}
                            <div className="px-3 pb-2 pt-1 flex items-center justify-end gap-2">
                              {cancelState.canCancel ? (
                                <BTTextButton
                                  variant="toolbar"
                                  className="mr-auto"
                                  disabled={cancellingId === order.id}
                                  onClick={() => handleCancelOrder(order.id)}
                                >
                                  {cancellingId === order.id
                                    ? "Cancelling…"
                                    : "Cancel"}
                                </BTTextButton>
                              ) : cancelState.minutesRemaining != null ? (
                                <BTText
                                  size="text-sm"
                                  tone="subtle"
                                  className="mr-auto"
                                >
                                  {cancelState.statusLabel}
                                </BTText>
                              ) : null}
                              <BTTextButton
                                variant="toolbar"
                                onClick={() => handleCraftOrder(order)}
                              >
                                Craft
                              </BTTextButton>
                              <BTTextButton
                                variant="toolbar"
                                disabled={fulfillingId === order.id}
                                onClick={() => handleFulfill(order.id)}
                              >
                                {fulfillingId === order.id
                                  ? "Fulfilling…"
                                  : "Fulfill"}
                              </BTTextButton>
                            </div>
                          </BTDataCard>
                        );
                      })}
                    </div>
                  )}
                </div>
              </div>
            )}
            {/* ── Normal right-panel content ────────────────────────────── */}
            {!showOrdersPanel && (
              <>
                <div className="flex min-h-0 flex-1 flex-col overflow-hidden text-white">
                  {craftQueue.length > 0 ? (
                    <div className="flex flex-col h-full">
                      <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                        <BTText
                          as="div"
                          size="text-sm"
                          tone="default"
                          className="mb-2 flex-shrink-0 text-left"
                        >
                          Queue ({craftQueue.length}/10 items):
                          {appConfig?.flags?.includes(
                            AppConfigFlag.DebugCraft,
                          ) && (
                            <span className="select-text">
                              {craftQueue.map((a) => a.item.id_nb).join(", ")}
                            </span>
                          )}
                        </BTText>
                        <BTTextButton
                          variant="toolbar"
                          height={24}
                          onClick={() => clearQueue()}
                          tooltip="Clear every item from the craft queue."
                        >
                          Clear Queue
                        </BTTextButton>
                      </div>
                      <div className="flex overflow-x-auto gap-2 pb-2">
                        {craftQueue.map((queueItem, index) => (
                          <div
                            key={index}
                            className="flex justify-start items-center text-white mb-2 flex-shrink-0"
                          >
                            <BTText
                              as="div"
                              size="text-sm"
                              tone="muted"
                              className="w-4 text-center"
                            >
                              {index + 1}.
                            </BTText>
                            <Tooltip
                              classNames={{
                                root: "pop-in pointer-events-none",
                              }}
                              destroyTooltipOnHide={true}
                              align={{ points: ["br", "bl"] }}
                              trigger={["hover"]}
                              getTooltipContainer={() => document.body}
                              overlay={
                                <ItemTooltip
                                  playerLevel={playerInfo?.level || 1}
                                  showIcon={false}
                                  item={queueItem.item.item}
                                />
                              }
                            >
                              <div
                                style={{
                                  background: getItemImageUrl2(
                                    queueItem?.item?.item?.model,
                                    0.75,
                                    iconVersion,
                                  ),
                                }}
                                className="h-[24px] w-[24px] cursor-pointer border-r border-neutral-900/95 bg-black/70"
                              ></div>
                            </Tooltip>
                            <button
                              type="button"
                              onClick={() => removeFromQueue(index)}
                              className="flex h-[22px] w-[22px] shrink-0 items-center justify-center transition-colors hover:opacity-80"
                              title="Remove from queue"
                            >
                              <img
                                src="/client/ui/destroy.webp"
                                alt="Remove from queue"
                                draggable={false}
                                className="h-[22px] w-[22px] shrink-0 object-contain"
                              />
                            </button>
                          </div>
                        ))}
                      </div>
                      <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                        <BTText as="div" size="text-sm" tone="default">
                          Total Ingredients:
                        </BTText>
                        <DAoCGold
                          price={calculateQueueIngredients.reduce(
                            (total, ing) =>
                              total +
                              (ing.info?.price || 0) *
                                Math.max(0, ing.needed - ing.currentCount),
                            0,
                          )}
                        />
                      </div>
                      <div className="flex justify-start content-start flex-wrap gap-1 overflow-y-auto flex-1 min-h-0">
                        {calculateQueueIngredients.map((ingredient) => (
                          <div
                            key={ingredient.id_nb}
                            className={`${getIngredientClassName(
                              ingredient,
                            )} flex h-[48px] items-center justify-start overflow-hidden border border-neutral-900/95 bg-black/55`}
                          >
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  ingredient?.info?.model || 1,
                                  1.5,
                                  iconVersion,
                                ),
                              }}
                              className="relative h-[48px] w-[48px] cursor-pointer border-r border-neutral-900/95 bg-black/70"
                            ></div>

                            <div className="flex h-[48px] min-w-0 flex-1 flex-col items-start justify-center overflow-hidden border-l border-neutral-900/95 bg-black/75 pl-1 pr-1 text-left leading-none">
                              <BTText
                                as="div"
                                bold
                                size="text-sm"
                                tone="gold"
                                truncate
                                className="w-full"
                              >
                                {ingredient.info?.name}
                              </BTText>
                              <div className="w-full flex justify-between items-center">
                                <BTText
                                  as="div"
                                  size="text-sm"
                                  tone={
                                    ingredient.currentCount < ingredient.needed
                                      ? "danger"
                                      : "gold"
                                  }
                                >
                                  {ingredient.currentCount}/{ingredient.needed}
                                </BTText>
                                <DAoCGold
                                  price={
                                    (ingredient.info?.price || 0) *
                                    Math.max(
                                      0,
                                      ingredient.needed -
                                        ingredient.currentCount,
                                    )
                                  }
                                />
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>
                  ) : selectedItem ? (
                    <div className="craft-recipe-sheet flex h-full min-h-0 flex-col gap-[8px] overflow-hidden">
                      <div className="craft-recipe-hero shrink-0 bt-border bg-[linear-gradient(180deg,rgba(18,15,10,0.96),rgba(8,7,5,0.92))] px-[18px] py-[18px] shadow-[inset_0_0_0_1px_rgba(0,0,0,0.7)]">
                        <div className="flex items-start gap-[18px]">
                          {appConfig?.flags?.includes(
                            AppConfigFlag.DebugCraft,
                          ) && (
                            <BTText
                              as="div"
                              size="text-sm"
                              tone="subtle"
                              className="absolute right-[12px] top-[8px] select-text"
                            >
                              {selectedItem.id_nb}
                            </BTText>
                          )}
                          <Tooltip
                            overlayClassName="pop-in pointer-events-none"
                            destroyTooltipOnHide={true}
                            placement="top"
                            trigger={["hover"]}
                            getTooltipContainer={() => document.body}
                            overlay={
                              <ItemTooltip
                                playerLevel={playerInfo?.level || 1}
                                showIcon={false}
                                item={selectedItem.item}
                              />
                            }
                          >
                            <BTItemSlot
                              background={getItemImageUrl2(
                                selectedItem?.item?.model,
                                2,
                                iconVersion,
                              )}
                              size={64}
                              surface="flat"
                              className="craft-recipe-main-slot shrink-0 bt-border bg-black"
                            />
                          </Tooltip>
                          <div className="min-w-0 flex-1">
                            <div className="flex min-w-0 items-start justify-between gap-[12px]">
                              <div className="min-w-0">
                                <BTText
                                  as="div"
                                  bold={true}
                                  size="text-xl"
                                  tone="gold"
                                  className="leading-none"
                                  truncate
                                >
                                  {selectedItem.name}
                                </BTText>

                                <div className="mt-[7px] flex flex-wrap items-center gap-[6px]">
                                  <span className="craft-recipe-badge bt-border text-[13px] text-[#bbab88]">
                                    <svg
                                      xmlns="http://www.w3.org/2000/svg"
                                      viewBox="0 0 24 24"
                                      fill="none"
                                      stroke="#8d7b5b"
                                      strokeWidth={1.5}
                                      className="h-[12px] w-[12px] shrink-0"
                                    >
                                      <path
                                        strokeLinecap="round"
                                        strokeLinejoin="round"
                                        d="M11.48 3.5a.562.562 0 0 1 1.04 0l2.125 5.111a.563.563 0 0 0 .475.345l5.518.442c.499.04.701.663.321.988l-4.204 3.602a.563.563 0 0 0-.182.557l1.285 5.385c.115.482-.411.86-.83.6l-4.725-2.885a.562.562 0 0 0-.586 0l-4.725 2.885c-.419.26-.945-.118-.83-.6l1.285-5.385a.563.563 0 0 0-.182-.557L2.663 10.386c-.38-.325-.178-.948.321-.988l5.518-.442a.563.563 0 0 0 .475-.345L11.48 3.5Z"
                                      />
                                    </svg>
                                    Skill {selectedItem.skill}
                                  </span>
                                  <span className="craft-recipe-badge bt-border text-[13px] text-[#bbab88]">
                                    <svg
                                      xmlns="http://www.w3.org/2000/svg"
                                      viewBox="0 0 24 24"
                                      fill="none"
                                      stroke="#8d7b5b"
                                      strokeWidth={1.5}
                                      className="h-[12px] w-[12px] shrink-0"
                                    >
                                      <path
                                        strokeLinecap="round"
                                        strokeLinejoin="round"
                                        d="M21 7.5 12 12.75 3 7.5m18 0-9-5.25L3 7.5m18 0v9l-9 5.25M3 7.5v9l9 5.25m0-9v9"
                                      />
                                    </svg>
                                    {selectedItem.ingredients.length} material
                                    {selectedItem.ingredients.length !== 1
                                      ? "s"
                                      : ""}
                                  </span>
                                </div>
                              </div>
                              <BTChip
                                surface="flat"
                                tone="highlight"
                                className="shrink-0 bg-black/65 px-[10px] py-[7px] text-[16px] leading-[16px] text-[#f1dfb3]"
                              >
                                {countToCraft}x
                              </BTChip>
                            </div>
                            {craftingItem ? (
                              <BTProgressBar
                                percent={percentage}
                                surface="flat"
                                className="mt-[16px] h-[24px] bg-black/70"
                                label={
                                  <BTText
                                    bold
                                    size="text-sm"
                                    className="text-slate-100"
                                  >
                                    Crafting...
                                  </BTText>
                                }
                              />
                            ) : (
                              <></>
                            )}
                          </div>
                        </div>
                        {pendingTownCraft && (
                          <BTText
                            as="div"
                            size="text-sm"
                            tone="warning"
                            className="mt-[8px] border border-[#6f5627]/70 bg-[#120e05]/90 px-3 py-2 text-center leading-4"
                          >
                            Craft this for {pendingTownCraft.npc.npcName}, then
                            bring it back:{" "}
                            <span className="text-neutral-100">
                              {pendingTownCraft.need.itemName}
                            </span>
                          </BTText>
                        )}
                      </div>
                      <div className="flex min-h-0 flex-1 flex-col">
                        <div className="mb-[8px] flex shrink-0 items-center justify-between px-[2px]">
                          <BTText
                            bold={true}
                            size="text-base"
                            tone="gold"
                            className="uppercase"
                          >
                            Materials
                          </BTText>
                          <div className="craft-total-price flex items-center gap-[8px] bt-border bg-black/25 px-[10px] py-[4px] text-[16px] text-[#c7b48b]">
                            <BTText bold={true} tone="subtle" size="text-sm">
                              Total
                            </BTText>
                            <DAoCGold
                              price={totalIngredientsPrice || 0}
                              small
                            />
                          </div>
                        </div>
                        <div className="craft-ingredients-table min-h-0 flex-1 overflow-y-auto bt-border bg-black/15">
                          {selectedRecipe?.ingredients.map((ingredient) => {
                            const missing = Math.max(
                              0,
                              ingredient.needed - ingredient.currentCount,
                            );
                            const hasEnough =
                              ingredient.currentCount >= ingredient.needed;

                            const fillPercent = Math.min(
                              100,
                              (ingredient.currentCount /
                                Math.max(1, ingredient.needed)) *
                                100,
                            );
                            const accentColor = hasEnough
                              ? "#b8d39b"
                              : "#e08a7b";

                            return (
                              <div
                                key={ingredient.id_nb}
                                className={`${getIngredientClassName(
                                  ingredient,
                                )} craft-ingredient-row relative bt-border-b before:absolute before:bottom-0 before:left-0 before:top-0 before:w-[3px] before:content-[''] last:border-b-0 ${
                                  hasEnough
                                    ? "before:bg-[#5c7050]/70"
                                    : "before:bg-[#8a4a3d]/70"
                                }`}
                              >
                                <div
                                  style={{
                                    background: getItemImageUrl2(
                                      ingredient?.info?.model || 1,
                                      1,
                                      iconVersion,
                                    ),
                                  }}
                                  className="h-[26px] w-[26px] bt-border bg-black/75 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]"
                                />
                                <div className="min-w-0">
                                  <BTText
                                    as="div"
                                    tone="default"
                                    size="text-sm"
                                    truncate
                                    className=""
                                  >
                                    {ingredient.info?.name ?? ingredient.id_nb}
                                  </BTText>
                                  <BTText
                                    as="div"
                                    tone="subtle"
                                    size="text-sm"
                                    className={`  ${
                                      hasEnough
                                        ? "text-[#b7a788]"
                                        : "text-[#d4725e]"
                                    }`}
                                  >
                                    {hasEnough
                                      ? "In pack"
                                      : `${missing} missing`}
                                  </BTText>
                                </div>
                                <div className="craft-ingredient-owned text-center">
                                  <BTText
                                    as="div"
                                    size="text-sm"
                                    tone={hasEnough ? "success" : undefined}
                                    className={
                                      hasEnough
                                        ? "leading-none"
                                        : " leading-none text-[#e08a7b]"
                                    }
                                  >
                                    {ingredient.currentCount}/
                                    {ingredient.needed}
                                  </BTText>
                                  <BTText
                                    as="div"
                                    size="text-sm"
                                    tone="subtle"
                                    className="mb-[4px]"
                                  >
                                    owned / need
                                  </BTText>
                                  <div className="h-[3px] w-full overflow-hidden rounded-full bg-black/50">
                                    <div
                                      className="h-full rounded-full"
                                      style={{
                                        width: `${fillPercent}%`,
                                        background: accentColor,
                                      }}
                                    />
                                  </div>
                                </div>
                                <div className="craft-ingredient-price flex justify-end pr-[2px]">
                                  <DAoCGold
                                    price={
                                      (ingredient.info?.price || 0) * missing
                                    }
                                    small
                                  />
                                </div>
                              </div>
                            );
                          })}
                        </div>
                        {/*<div className="max-h-[100px] text-xs overflow-y-scroll">
                    <div>Debug</div>
                    <br/>
                    craftQueueLength: {craftQueue.length}
                    <br/>
                    needCraftQueueIngredients: {calculateQueueIngredients.some(
                      (ing) => ing.needed > ing.currentCount,
                    ) ? 'needed' : 'not needed'}
                    <br/>
                    buyButtonDisabled: {selectedRecipe?.buyButtonDisabled ? "true" : "false"}
                    <br/>
                    ingreds {JSON.stringify(selectedRecipe?.ingredients)}
                  </div>*/}
                      </div>
                    </div>
                  ) : (
                    <BTEmptyState className="h-full flex-col gap-[12px]">
                      <div className="flex h-[56px] w-[56px] items-center justify-center bt-border border-dashed bg-black/20">
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.2}
                          stroke="#8d7b5b"
                          className="h-[26px] w-[26px]"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M3.75 9.776c0-.399.257-.75.634-.874l7.5-2.475a1.5 1.5 0 0 1 .942 0l7.5 2.475c.377.124.634.475.634.874v8.199a1.5 1.5 0 0 1-1.5 1.5H5.25a1.5 1.5 0 0 1-1.5-1.5v-8.2Z"
                          />
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M3.75 9.5 12 12.25l8.25-2.75M12 12.25v9"
                          />
                        </svg>
                      </div>
                      Select a recipe to inspect its materials.
                    </BTEmptyState>
                  )}
                </div>
                <div className="relative mt-[4px] flex w-full min-w-0 shrink-0 items-center justify-between gap-[4px]">
                  {buyError && (
                    <div
                      onClick={() => {
                        setBuyError("");
                        setBuyErrorFading(false);
                      }}
                      style={{
                        transition: "opacity 0.7s ease",
                        opacity: buyErrorFading ? 0 : 1,
                      }}
                      className="absolute bottom-[76px] left-[80px] w-[300px] border border-red-900/80 bg-[#120808]/95 px-4 py-2 text-sm"
                    >
                      <div className="text-red-500">{buyError}</div>
                    </div>
                  )}
                  <div className="craft-quantity-stepper bt-border pr-[1px] mr-[4px] flex items-center gap-[3px]">
                    <BTText size="text-sm" tone="gold" className="px-1">
                      QTY
                    </BTText>
                    <BTButton
                      sizing="icon"
                      className="craft-stepper-button !h-[35px] !w-[32px] min-w-0 px-0"
                      onClick={(e) =>
                        setCountToCraft((a) =>
                          Math.max(1, a - (e.shiftKey ? 10 : 1)),
                        )
                      }
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="size-3"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M15.75 19.5 8.25 12l7.5-7.5"
                        />
                      </svg>
                    </BTButton>
                    <BTTextField
                      //onFocus={() => setWindowHasFocus(true)}
                      //onBlur={() => setWindowHasFocus(false)}
                      onChange={(e) => setCountToCraft(e.target.valueAsNumber)}
                      value={countToCraft}
                      type="number"
                      min={1}
                      max={999}
                      surface="flat"
                      className="craft-stepper-input h-[33px] w-[30px] bg-black/60 px-0 py-0 text-center text-[16px] text-[#f5ecd6]"
                    />
                    <BTButton
                      sizing="icon"
                      className="craft-stepper-button !h-[35px] !w-[32px] min-w-0 px-0"
                      onClick={(e) =>
                        setCountToCraft((a) =>
                          Math.min(999, a + (e.shiftKey ? 10 : 1)),
                        )
                      }
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="size-3"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="m8.25 4.5 7.5 7.5-7.5 7.5"
                        />
                      </svg>
                    </BTButton>
                  </div>
                  <div className="flex min-w-0 items-center gap-[0px]">
                    <BTTextButton
                      variant="action"
                      height={35}
                      disabled={isBuyButtonDisabled}
                      onClick={() =>
                        onBuyIngredients(
                          craftQueue,
                          calculateQueueIngredients,
                          buyIngredients,
                          refetchInventory,
                          setBuyError,
                          selectedRecipe,
                        )
                      }
                    >
                      Buy Missing
                    </BTTextButton>
                    <Menu
                      as="div"
                      className="relative inline-block text-left mr-[6px]"
                    >
                      <MenuButton
                        as={BTButton}
                        sizing="icon"
                        disabled={!selectedRecipe}
                        className="ysabeauBold !h-[35px]"
                        icon={
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="size-3 shrink-0"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="m19.5 8.25-7.5 7.5-7.5-7.5"
                            />
                          </svg>
                        }
                      />
                      <MenuItems
                        as={BTMenuItems}
                        surface="flat"
                        anchor="top end"
                        className="craft-materials-menu z-[1000] w-[158px]"
                      >
                        <MenuItem>
                          {({ focus }) => (
                            <BTMenuItemButton
                              data-focus={focus ? "" : undefined}
                              disabled={!selectedRecipe || cannotAffordFullSet}
                              onClick={() =>
                                onBuyIngredients(
                                  craftQueue,
                                  calculateQueueIngredients,
                                  buyIngredients,
                                  refetchInventory,
                                  setBuyError,
                                  selectedRecipe,
                                  true,
                                )
                              }
                            >
                              Buy full set
                            </BTMenuItemButton>
                          )}
                        </MenuItem>
                        <MenuItem>
                          {({ focus }) => (
                            <BTMenuItemButton
                              data-focus={focus ? "" : undefined}
                              onClick={onClickMax}
                              disabled={!selectedRecipe}
                            >
                              Set max quantity
                            </BTMenuItemButton>
                          )}
                        </MenuItem>
                      </MenuItems>
                    </Menu>
                    <BTTextButton
                      variant="primary"
                      colorScheme="yellow"
                      height={35}
                      disabled={false && !isBuyButtonDisabled}
                      onClick={() => onClickCraft()}
                      className="w-[110px] !text-[14px]"
                    >
                      {isProcessingQueue
                        ? "Cancel Queue"
                        : craftQueue.length > 0
                          ? "Craft Queue"
                          : craftingItem
                            ? "Cancel"
                            : "Craft"}
                    </BTTextButton>
                  </div>
                </div>
              </>
            )}
          </BTPanel>
        </div>
      )}

      {/* ── Order Craft Modal ─────────────────────────────────────────── */}
      {craftOrderModal && (
        <OrderCraftModal
          order={craftOrderModal.order}
          stats={craftOrderModal.stats}
          realm={playerInfo?.realm ?? 0}
          iconVersion={iconVersion}
          onClose={() => setCraftOrderModal(null)}
        />
      )}

      {/* ── New Order Modal ───────────────────────────────────────────── */}
      {showNewOrderModal && (
        <NewCraftOrderModal
          playerClassId={playerInfo?.classId ?? 0}
          playerLevel={playerInfo?.level ?? 50}
          playerRealm={playerInfo?.realm}
          ingredientPrices={ingredientPrices}
          onPlaced={() => {
            fetchMyOrders();
            fetchOrdersList();
          }}
          onClose={() => setShowNewOrderModal(false)}
        />
      )}
    </div>
  );
}
class CraftCategory {
  name: string;
  items: CraftRecipe[];
  constructor(name: string) {
    this.name = name;
    this.items = [];
  }
}
/*
class CraftCategoryItem {
  id_nb!: string;
  model!: number;
  skill!: number;
  name!: string
  item!: InventoryItem;
}*/
export class CraftIngredient {
  hasEnough!: boolean;
  id_nb!: string;
}

export class CraftRecipesResponse {
  success!: boolean;
  recipes!: CraftRecipe[];
  ingredients!: Array<CraftRecipeIngredient>;
}
class CraftRecipeIngredient {
  id_nb!: string;
  name!: string;
  model!: number;
  price!: number;
}
export class CraftRecipe {
  id_nb!: string;
  name!: string;
  skill!: number;
  ingredients!: Array<{ id_nb: string; count: number }>;
  item!: InventoryItem;
}
/*
    {
      categories: [
      {
          name: "swords",
          realm: "Midgard",
          items: [

          ]
      },
      overrideNames: [
      {
      }
      ]

    }
    {
      id_nb: bronzesword3,

    }*/

class ManualCraftCategories {
  skillCategories?: Array<{
    skill: string;
    realm: string;
    categories?: Array<{
      name: string;
      items: Array<string>;
    }>;
  }>;
  renameCategories?: Array<{
    from: string;
    to: string;
  }>;
}
class ParentCraftCategory {
  children!: CraftCategory[];
}
export default Craft;
