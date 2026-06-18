import React, { useEffect, useMemo, useState, useCallback } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  AppConfigFlag,
  CraftSkill,
  craftSkills,
  eCraftingSkill,
  getCraftSkillName,
  getItemImageUrl2,
  getRealmName,
} from "../../util";
import DAoCButton from "../components/DAoCButton";
import { useIconVersion } from "../hooks/useIconVersion";

import "react-toastify/dist/ReactToastify.css";
import { useInterval } from "../../hooks/useInterval";
import { buyIngredients, craftItem, craftItemQueue } from "../api/inventory";
import { changeCraftSkill, PlayerInfo } from "../api/player";
import ItemTooltip from "../components/ItemTooltip";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";

const SC_MODEL_MAP: Record<string, number> = {};
for (const r of spellcraftData as any[]) {
  if (r.id_nb) SC_MODEL_MAP[r.id_nb.toLowerCase()] = r.model;
}
import Tooltip from "rc-tooltip";
import { Menu, MenuButton, MenuItems, MenuItem } from "@headlessui/react";
import { httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";
import { useQuery } from "@tanstack/react-query";
import DAoCGold from "../components/DAoCGold";
import { useClientStore } from "../../store/clientStore";
import craftCategories from "../../data/craft_categories.json";
import DAoCButtonSmall from "../components/DAoCButtonSmall";
import {
  KeepReforgeOrder,
  getKeepReforgeCrafterOrders,
  startKeepReforge,
} from "../api/keepReforge";
import {
  getCraftItemClassName,
  getCraftSkill,
  onBuyIngredients,
} from "../utils/craftUtils";
import OrderCraftModal from "./OrderCraftModal";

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

    return (
      <div className="flex justify-between items-center w-full">
        <button
          tabIndex={-1}
          onFocus={(e) => e.target.blur()}
          onClick={() => onSelect(item)}
          className={`${getCraftItemClassName(
            playerInfo,
            chosenCraftSkill,
            item,
          )} px-4 w-full text-sm flex justify-start items-center ${
            selectedItem === item ? "text-yellow-500 bg-neutral-700" : ""
          }`}
        >
          <Tooltip
            overlayClassName="pop-in pointer-events-none"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={
              <ItemTooltip
                playerLevel={playerInfo?.level || 1}
                showIcon={false}
                item={item.item}
              />
            }
          >
            <div
              style={{
                background: getItemImageUrl2(
                  item?.item?.model,
                  categoryName ? 0.75 : 1,
                  iconVersion,
                ),
              }}
              className={`mr-1 rounded-lg cursor-pointer border border-transparent ${
                categoryName ? "w-[24px] h-[24px]" : "w-[32px] h-[32px]"
              }`}
            ></div>
          </Tooltip>
          <div className="text-btgold">{displayName}</div>
          <div className="ml-auto">{item.skill}</div>
        </button>
        <DAoCButtonSmall
          onClick={() => onAddToQueue(item, 1)}
          className="baseButton text-xs flex items-center justify-center w-14 h-4"
          title="Add to queue"
        >
          + Add
        </DAoCButtonSmall>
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
}
function Craft({
  chosenCraftSkill,
  setChosenCraftSkill,
  inventoryItems,
  refetchInventory,
  playerInfo,
  updatePlayerInfo,
  showOrdersPanel,
  setShowOrdersPanel,
}: Props) {
  const { iconVersion } = useIconVersion();
  const [craftOrderModal, setCraftOrderModal] = useState<any | null>(null);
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
    if (!playerInfo) {
      return {
        success: false,
        recipes: [],
        ingredients: [],
      };
    }
    const cacheKey = `craftRecipes_${chosenCraftSkill}_realm${playerInfo?.realm}`;
    if (localStorage.getItem(cacheKey)) {
      const cachedCraftRecipes = JSON.parse(
        localStorage.getItem(cacheKey) || "{}",
      );
      if (cachedCraftRecipes.expireTime <= Date.now()) {
        localStorage.removeItem(cacheKey);
      } else {
        // console.log(
        //     `[Craft] cache yes cachedCraftRecipes key: ${cacheKey}, recipes: ${JSON.stringify(
        //         cachedCraftRecipes,
        //     )}`,
        // );
        return cachedCraftRecipes;
      }
    } else {
    }
    if (!playerInfo) {
      return {
        success: false,
        recipes: [],
        ingredients: [],
      };
    }
    const response: any = await httpPost(`craft/recipes`, {
      type: chosenCraftSkill,
      realm: playerInfo?.realm,
    });

    console.log("craftRecipes response", response);
    console.log(
      `[Craft] cache no response ${cacheKey}, resp: ${JSON.stringify(response)}`,
    );
    if (!response.success) {
      return {
        success: false,
        recipes: [],
        ingredients: [],
      };
    }

    const data: CraftRecipesResponse = response.recipes;

    if (data.success) {
      localStorage.setItem(
        cacheKey,
        JSON.stringify({
          recipes: data.recipes,
          ingredients: data.ingredients,
          expireTime: Date.now() + 1200000,
        }),
      );
    }
    return data;
  };

  const key = `crafting_${chosenCraftSkill}_realm${playerInfo?.realm}_recipes`;

  console.log(`[Craft] key ${key}`);
  const { data: craftRecipes } = useQuery({
    queryKey: [key],
    queryFn: fetchCraftRecipes,
    enabled: !!playerInfo,
    staleTime: 120000,
  });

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
      (a) => a.skill <= playerCraftSkill + 100,
    );
    if (!selectedItem) {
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
      if (playerCraftSkill + 100 >= craftItem.skill) {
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
  const [ordersButtonHovered, setOrdersButtonHovered] = useState(false);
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
  const [keepReforgeOrders, setKeepReforgeOrders] = useState<
    KeepReforgeOrder[]
  >([]);
  const [keepReforgeLoading, setKeepReforgeLoading] = useState(false);
  const [keepReforgeCrafterRewards, setKeepReforgeCrafterRewards] = useState({
    bounty: 0,
    skill: 0,
  });
  // action loading
  const [assigningId, setAssigningId] = useState<string | null>(null);
  const [fulfillingId, setFulfillingId] = useState<string | null>(null);
  const [cancellingId, setCancellingId] = useState<string | null>(null);
  const [startingKeepReforgeId, setStartingKeepReforgeId] = useState<
    string | null
  >(null);
  const [priceRequestInputs, setPriceRequestInputs] = useState<
    Record<string, string>
  >({});
  const [sendingRequestId, setSendingRequestId] = useState<string | null>(null);
  const [requestedOrderIds, setRequestedOrderIds] = useState<Set<string>>(
    () => {
      try {
        const saved = localStorage.getItem("craft_requestedOrderIds");
        if (saved) return new Set<string>(JSON.parse(saved));
      } catch {}
      return new Set<string>();
    },
  );

  const updateRequestedOrderIds = (
    updater: (prev: Set<string>) => Set<string>,
  ) => {
    setRequestedOrderIds((prev) => {
      const next = updater(prev);
      try {
        localStorage.setItem(
          "craft_requestedOrderIds",
          JSON.stringify([...next]),
        );
      } catch {}
      return next;
    });
  };

  const handleSendPriceRequest = async (orderId: string) => {
    const goldStr = priceRequestInputs[orderId] ?? "";
    const priceCopper = Math.round(parseFloat(goldStr) * 10000);
    if (!goldStr || isNaN(priceCopper) || priceCopper <= 0) return;
    setSendingRequestId(orderId);
    try {
      const res = await httpPost("craft/order/requestPrice", {
        orderId,
        priceCopper,
      });
      if (res?.success) {
        setPriceRequestInputs((prev) => {
          const n = { ...prev };
          delete n[orderId];
          return n;
        });
        updateRequestedOrderIds((prev) => new Set(prev).add(orderId));
      } else alert(res?.error ?? "Failed to send price request");
    } catch (e) {
      console.error("[Craft] sendPriceRequest error", e);
    } finally {
      setSendingRequestId(null);
    }
  };
  const [ordersTab, setOrdersTab] = useState<"browse" | "mine" | "keepReforge">(
    "browse",
  );
  const [ordersSearch, setOrdersSearch] = useState("");

  // Browse list with own orders stripped out (by ID, handles multi-char accounts)
  const browsePlayers = useMemo(() => {
    const myOrderIds = new Set(myPlaced.map((o: any) => String(o.id)));
    return ordersPlayers
      .map((p: any) => ({
        ...p,
        orders: (p.orders as any[]).filter(
          (o: any) => !myOrderIds.has(String(o.id)),
        ),
      }))
      .filter((p: any) => (p.orders as any[]).length > 0);
  }, [ordersPlayers, myPlaced]);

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
        const fresh = players.find(
          (p: any) => p.playerName === prev.playerName,
        );
        if (!fresh) return null;
        // Clear "Requested" state for orders no longer in the fresh list
        const freshIds = new Set(
          (fresh.orders as any[]).map((o: any) => String(o.id)),
        );
        updateRequestedOrderIds((ids) => {
          const next = new Set(ids);
          for (const id of ids) {
            if (!freshIds.has(id)) next.delete(id);
          }
          return next;
        });
        return fresh;
      });
    } catch (e) {
      console.error("[Craft] fetchOrdersList error", e);
    } finally {
      setOrdersListLoading(false);
    }
  };

  const fetchMyOrders = async () => {
    if (!playerInfo) return;
    setMyOrdersLoading(true);
    try {
      const res = await httpPost("craft/order/myOrders", {});
      setMyAssigned(res?.assignedToMe ?? []);
      setMyPlaced(res?.myOpenOrders ?? []);
    } catch (e) {
      console.error("[Craft] fetchMyOrders error", e);
    } finally {
      setMyOrdersLoading(false);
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

  const handleAssign = async (orderId: string) => {
    setAssigningId(orderId);
    try {
      const res = await httpPost("craft/order/assign", { orderId });
      if (res?.success) {
        await Promise.all([fetchOrdersList(), fetchMyOrders()]);
      } else alert(res?.error ?? "Failed to assign order");
    } catch (e) {
      console.error("[Craft] assign error", e);
    } finally {
      setAssigningId(null);
    }
  };

  const handleStartKeepReforge = async (orderId: string) => {
    setStartingKeepReforgeId(orderId);
    try {
      const res = await startKeepReforge(orderId);
      if (res?.success) {
        await fetchKeepReforgeOrders();
        refetchInventory();
      } else alert(res?.error ?? "Failed to start keep reforge");
    } catch (e) {
      console.error("[Craft] start keep reforge error", e);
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
      } else alert(res?.error ?? "Failed to fulfill order");
    } catch (e) {
      console.error("[Craft] fulfill error", e);
    } finally {
      setFulfillingId(null);
    }
  };

  const handleCancelOrder = async (orderId: string) => {
    setCancellingId(orderId);
    try {
      const res = await httpPost("craft/order/cancel", { orderId });
      if (res?.success) {
        await fetchMyOrders();
      } else alert(res?.error ?? "Failed to cancel order");
    } catch (e) {
      console.error("[Craft] cancel error", e);
    } finally {
      setCancellingId(null);
    }
  };

  const handleCraftOrder = (order: any) => {
    const stats = resolveItemStats(order);
    setCraftOrderModal({ order, stats: stats ?? {} });
  };

  // Initial load + polling when panel is open
  useEffect(() => {
    if (!showOrdersPanel) return;
    fetchOrdersList();
    fetchMyOrders();
    fetchKeepReforgeOrders();
    const id = setInterval(() => {
      fetchOrdersList();
      fetchMyOrders();
      fetchKeepReforgeOrders();
    }, 12000);
    return () => clearInterval(id);
  }, [showOrdersPanel, chosenCraftSkill]);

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

  const getKeepReforgeMaterialsLabel = (order: KeepReforgeOrder) => {
    const count = Math.max(0, order.materialsRequired);
    const name = order.requiredMaterialName || "materials";
    return `${count} ${name}`;
  };

  const getKeepReforgeRewardLabel = (order: KeepReforgeOrder) => {
    const rewards: string[] = [];
    if (keepReforgeCrafterRewards.skill > 0) {
      rewards.push(
        `+${keepReforgeCrafterRewards.skill} ${order.requiredCraftSkillName}`,
      );
    }
    if (keepReforgeCrafterRewards.bounty > 0 && !order.isMine) {
      rewards.push(`${keepReforgeCrafterRewards.bounty} BP`);
    }
    return rewards.join(" + ");
  };

  if (!playerInfo) return <div></div>;
  if (parentCraftCategories?.length === 0) return <div></div>;

  const totalIngredientsPrice = selectedRecipe?.ingredients
    .filter((a) => a.needed > a.currentCount)
    .reduce(
      (acc, a) => acc + (a.info?.price || 0) * (a.needed - a.currentCount),
      0,
    );

  const isBuyButtonDisabled =
    craftQueue.length > 0
      ? calculateQueueIngredients.every((ing) => ing.currentCount >= ing.needed)
      : selectedRecipe?.buyButtonDisabled;

  return (
    <div
      className="w-full h-full"
      id={chosenCraftSkill.toString() ?? "nocraftmm"}
    >
      {chosenCraftSkill == eCraftingSkill.BasicCrafting && (
        <div className="w-full h-full  flex flex-col">
          <div>
            <div
              data-tauri-drag-region
              className="overflow-hidden flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0"
            >
              <Tooltip
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                overlay={
                  <div className="px-2 py-1 bg-black text-white">
                    Click to refresh your items
                  </div>
                }
              >
                <div
                  className="text-lg font-bold ysabeauBold text-btgold"
                  onClick={() => {
                    console.log("[Craft] onClickCraft refetchInventory");
                    refetchManualCraftCategories();
                    refetchInventory();
                  }}
                >
                  Craft
                </div>
              </Tooltip>
              <div className="flex justify-start items-center">
                <Menu as="div" className="relative inline-block text-left">
                  <div>
                    <MenuButton className="inline-flex w-full justify-center items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                      <div>{getCraftSkillName(chosenCraftSkill)}</div>
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="ml-1 w-4 h-4"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="m19.5 8.25-7.5 7.5-7.5-7.5"
                        />
                      </svg>
                    </MenuButton>
                  </div>
                  {/* <Transition
                                        as="div"
                                        enter="transition ease-out duration-100"
                                        enterFrom="transform opacity-0 scale-95"
                                        enterTo="transform opacity-100 scale-100"
                                        leave="transition ease-in duration-75"
                                        leaveFrom="transform opacity-100 scale-100"
                                        leaveTo="transform opacity-0 scale-95"
                                    > */}
                  <MenuItems
                    transition
                    className="absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none"
                  >
                    <div className="px-1 py-1 text-white ">
                      {craftSkills.map((skill: any, key) => (
                        <MenuItem key={`${key}-${skill.name}`}>
                          {({}) => (
                            <button
                              className="w-full mb-2 text-xs text-left hover:text-yellow-500"
                              onClick={() => setChosenCraftSkill(skill.name)}
                            >
                              {skill.name}
                            </button>
                          )}
                        </MenuItem>
                      ))}
                    </div>
                  </MenuItems>
                  {/* </Transition> */}
                </Menu>

                <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md">
                  <div className="absolute inset-0 text-sm leading-none alignMiddle z-50">
                    {getCraftSkill(playerInfo, chosenCraftSkill)}/1100
                  </div>
                  <div
                    className="absolute inset-0 redbar h-6"
                    style={{
                      width:
                        (getCraftSkill(playerInfo, chosenCraftSkill) / 1100) *
                          100 +
                        "%",
                    }}
                  ></div>
                </div>
              </div>
            </div>

            <div className="p-4 mt-2">
              <div className="text-xl font-bold text-left w-full mb-2">
                Select a Tradeskill
              </div>
              <button
                onClick={() => onChangeCraftSkill(eCraftingSkill.Alchemy)}
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/alchemy.webp" className="w-10 h-10" />
                <div>Alchemy</div>
              </button>
              <button
                onClick={() => onChangeCraftSkill(eCraftingSkill.ArmorCrafting)}
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/armorcraft.webp" className="w-10 h-10" />
                <div>Armorcraft</div>
              </button>
              <button
                onClick={() => onChangeCraftSkill(eCraftingSkill.Fletching)}
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/fletching.webp" className="w-10 h-10" />
                <div>Fletching</div>
              </button>
              <button
                onClick={() => onChangeCraftSkill(eCraftingSkill.SpellCrafting)}
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/spellcrafting.webp" className="w-10 h-10" />
                <div>Spellcrafting</div>
              </button>
              <button
                onClick={() => onChangeCraftSkill(eCraftingSkill.Tailoring)}
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/tailoring.webp" className="w-10 h-10" />
                <div>Tailoring</div>
              </button>
              <button
                onClick={() =>
                  onChangeCraftSkill(eCraftingSkill.WeaponCrafting)
                }
                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
              >
                <img src="/client/weaponcraft.webp" className="w-10 h-10" />
                <div>Weaponcraft</div>
              </button>
            </div>
          </div>
        </div>
      )}
      {chosenCraftSkill !== eCraftingSkill.BasicCrafting && (
        <div className="w-full h-full flex flex-row">
          {/* LEFT PANEL: Skill header + search + recipe list */}
          <div className="w-[380px] shrink-0 flex flex-col h-full border-r border-neutral-800/50">
            <div
              data-tauri-drag-region
              className="relative flex justify-start items-center pt-1 pb-2 shrink-0 w-full"
            >
              <Tooltip
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                overlay={
                  <div className="px-2 py-1 bg-black text-white">
                    Click to refresh your items
                  </div>
                }
              >
                <div
                  className="text-lg font-bold ysabeauBold -mt-0 ml-3 shrink-0 text-btgold"
                  onClick={() => {
                    refetchManualCraftCategories();
                    refetchInventory();
                  }}
                >
                  Craft
                </div>
              </Tooltip>
              {/* Skill name + progress bar pinned together at the right edge */}
              <div className="absolute right-2 top-[40%] -translate-y-1/2 flex items-center gap-2">
                <Menu
                  as="div"
                  className="relative"
                  style={{ width: "fit-content" }}
                >
                  <MenuButton className="inline-flex items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                    <span className="leading-none max-w-[150px] overflow-hidden whitespace-nowrap text-ellipsis text-btgold">
                      {getCraftSkillName(chosenCraftSkill)}
                    </span>
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={1.5}
                      stroke="currentColor"
                      className="ml-1 w-4 h-4 shrink-0 text-[#ac9f93]"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="m19.5 8.25-7.5 7.5-7.5-7.5"
                      />
                    </svg>
                  </MenuButton>
                  <MenuItems className="absolute left-1/2 -translate-x-1/2 mt-2 w-32 origin-top divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none z-50">
                    <div className="px-1 py-1 text-white">
                      {craftSkills.map((skill: CraftSkill, key) => (
                        <MenuItem key={`${key}-${skill.name}-${skill.value}`}>
                          {({}) => (
                            <button
                              className="w-full mb-2 text-xs text-left text-btgold hover:text-yellow-300"
                              onClick={() => {
                                setChosenCraftSkill(skill.value);
                                setSearchItemsToShow([]);
                              }}
                            >
                              {skill.name}
                            </button>
                          )}
                        </MenuItem>
                      ))}
                    </div>
                  </MenuItems>
                </Menu>
                <div className="bg-neutral-900 w-[100px] h-6 rounded-md overflow-hidden relative shrink-0 mt-1">
                  <div className="absolute inset-0 text-sm mt-px z-50 text-center">
                    {getCraftSkill(playerInfo, chosenCraftSkill)}/1100
                  </div>
                  <div
                    className="absolute inset-0 redbar h-6"
                    style={{
                      width:
                        (getCraftSkill(playerInfo, chosenCraftSkill) / 1100) *
                          100 +
                        "%",
                    }}
                  ></div>
                </div>
              </div>
            </div>
            <input
              className="px-2 mx-2 my-1 bg-neutral-800 focus:outline-none shrink-0"
              placeholder="Search for an item"
              onChange={(e) => onSearchChange(e)}
            />
            <div className="flex-1 overflow-y-auto text-left min-h-0">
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
                parentCraftCategories.map((parent: ParentCraftCategory, key) =>
                  parent.children.map((category: CraftCategory) => (
                    <div className="px-2" key={`${key}-${category.name}`}>
                      <div
                        onFocus={(e) => e.target.blur()}
                        className="flex justify-start items-center text-sm"
                        onClick={() => onClickCategory(category)}
                      >
                        {!openedCategories.includes(category.name) ? (
                          <button className="relative bg-neutral-800 border border-neutral-700 rounded-2xl w-[16px] h-[16px] shrink-0">
                            <div className="absolute top-[30%] text-lg alignMiddle3 ">
                              -
                            </div>
                          </button>
                        ) : (
                          <button className="relative bg-neutral-800 border border-neutral-700 rounded-2xl w-[16px] h-[16px] shrink-0">
                            <div className="absolute top-[30%] text-lg alignMiddle3 ">
                              +
                            </div>
                          </button>
                        )}

                        <button className="text-left font-bold w-full px-1 text-btgold">
                          {category.name}
                        </button>
                      </div>
                      {openedCategories.includes(category.name) &&
                        category.items.map((item: CraftRecipe) => (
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
                        ))}
                    </div>
                  )),
                )}
            </div>
          </div>

          {/* RIGHT PANEL: Item details + ingredients + buttons */}
          <div className="relative flex-1 flex flex-col h-full overflow-hidden">
            {/* Orders toggle button — always top-left of right panel */}
            <button
              onClick={() => setShowOrdersPanel(!showOrdersPanel)}
              onMouseEnter={() => setOrdersButtonHovered(true)}
              onMouseLeave={() => setOrdersButtonHovered(false)}
              className="absolute z-10 ysabeauBold font-bold"
              style={{
                width: "128px",
                height: "27.6px",
                left: "2px",
                top: "4px",
                lineHeight: "0px",
                cursor: "pointer",
                opacity: showOrdersPanel ? 0.8 : 0.5,
                color:
                  showOrdersPanel || ordersButtonHovered
                    ? "#ff0000"
                    : "rgb(192, 192, 192)",
                background:
                  showOrdersPanel || ordersButtonHovered
                    ? "url(/client/charbutton_normalhighlightups.webp) 0 0 / 100% 100%"
                    : "url(/client/charbutton_normalups.webp) 0 0 / 100% 100%",
              }}
            >
              Orders
            </button>
            {/* ── Orders panel ─────────────────────────────────────────── */}
            {showOrdersPanel && (
              <div className="flex-1 flex flex-col h-full overflow-hidden w-full">
                {/* ── Tab bar + refresh (always visible) ── */}
                <div
                  className="flex shrink-0 gap-1 pb-1"
                  style={{
                    paddingTop: "36px",
                    paddingLeft: "4px",
                    paddingRight: "4px",
                  }}
                >
                  {ordersTab === "browse" && selectedOrdersPlayer ? (
                    <button
                      onClick={() => setSelectedOrdersPlayer(null)}
                      className="text-xs px-3 py-1 border border-neutral-700 text-neutral-400 hover:text-neutral-200"
                    >
                      &larr; Back
                    </button>
                  ) : (
                    <>
                      <button
                        onClick={() => {
                          setOrdersTab("browse");
                          setSelectedOrdersPlayer(null);
                        }}
                        className={`text-xs px-3 py-1 border ${ordersTab === "browse" ? "border-neutral-500 bg-neutral-700 text-white" : "border-neutral-700 text-neutral-400 hover:text-neutral-200"}`}
                      >
                        Browse
                      </button>
                      <button
                        onClick={() => {
                          setOrdersTab("mine");
                          setSelectedOrdersPlayer(null);
                        }}
                        className={`text-xs px-3 py-1 border ${ordersTab === "mine" ? "border-neutral-500 bg-neutral-700 text-white" : "border-neutral-700 text-neutral-400 hover:text-neutral-200"}`}
                      >
                        Accepted
                        {myAssigned.length > 0 ? ` (${myAssigned.length})` : ""}
                      </button>
                      <button
                        onClick={() => {
                          setOrdersTab("keepReforge");
                          setSelectedOrdersPlayer(null);
                        }}
                        className={`text-xs px-3 py-1 border ${ordersTab === "keepReforge" ? "border-neutral-500 bg-neutral-700 text-white" : "border-neutral-700 text-neutral-400 hover:text-neutral-200"}`}
                      >
                        Keep Reforging
                        {keepReforgeOrders.length > 0
                          ? ` (${keepReforgeOrders.length})`
                          : ""}
                      </button>
                    </>
                  )}
                  <div className="flex-1" />
                  <button
                    onClick={() => {
                      fetchOrdersList();
                      fetchMyOrders();
                      fetchKeepReforgeOrders();
                    }}
                    className="text-xs px-2 py-1 border border-neutral-700 text-neutral-400 hover:text-neutral-200"
                  >
                    &#8635;
                  </button>
                </div>

                {/* ── Browse: player list ── */}
                {ordersTab === "browse" && !selectedOrdersPlayer && (
                  <div className="flex-1 flex flex-col overflow-hidden min-h-0 w-full">
                    {/* Search bar */}
                    <div className="pl-1 pr-1 pb-1 shrink-0">
                      <input
                        type="text"
                        placeholder="Search player…"
                        value={ordersSearch}
                        onChange={(e) => setOrdersSearch(e.target.value)}
                        className="w-full px-2 py-1 text-xs bg-neutral-800 border border-neutral-600 text-neutral-100 placeholder-neutral-500 focus:outline-none focus:border-neutral-400"
                      />
                    </div>
                    <div className="flex-1 overflow-y-auto min-h-0 px-1">
                      {ordersListLoading && ordersPlayers.length === 0 && (
                        <div className="flex items-center justify-center h-16 text-neutral-500 text-xs">
                          Loading…
                        </div>
                      )}
                      {!ordersListLoading && browsePlayers.length === 0 && (
                        <div className="flex items-center justify-center h-16 text-neutral-500 text-xs">
                          No open orders for your realm.
                        </div>
                      )}
                      {browsePlayers
                        .filter(
                          (p: any) =>
                            !ordersSearch ||
                            (p.playerName as string)
                              .toLowerCase()
                              .includes(ordersSearch.toLowerCase()),
                        )
                        .map((p: any) => {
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
                            <button
                              key={p.playerName}
                              className="w-full flex items-center px-3 py-2.5 border-b border-[#4b3d22] bg-black/35 hover:bg-black/60 text-left"
                              onClick={() => setSelectedOrdersPlayer(p)}
                            >
                              <div className="flex-1 min-w-0">
                                <div className="text-sm text-white font-semibold">
                                  {p.playerName}
                                </div>
                                <div className="text-[10px] text-neutral-400 mt-0.5">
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
                                </div>
                              </div>
                            </button>
                          );
                        })}
                    </div>
                  </div>
                )}

                {/* ── Browse: player detail (orders page) ── */}
                {ordersTab === "browse" && selectedOrdersPlayer && (
                  <div className="flex-1 overflow-y-auto min-h-0 pt-1">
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
                        return (
                          <div
                            key={order.id}
                            className="mx-2 mb-2 border border-[#4b3d22] bg-black/35"
                          >
                            {/* Order header */}
                            <div className="flex items-start justify-between px-3 pt-2.5 pb-1.5 border-b border-[#4b3d22]">
                              <div className="flex-1 min-w-0 pr-2">
                                <div className="text-sm font-semibold text-neutral-100">
                                  {displayName}
                                  {minQ ? (
                                    <span className="ml-1 text-xs text-neutral-400 font-normal">
                                      min {minQ}%
                                    </span>
                                  ) : null}
                                </div>
                              </div>
                            </div>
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
                                      <div className="text-xs text-neutral-300">
                                        {gemName}
                                      </div>
                                    </div>
                                  );
                                })}
                              </div>
                            )}
                            {/* Send Price Request */}
                            <div className="px-3 pb-2 pt-1 flex items-center gap-2 justify-end">
                              {requestedOrderIds.has(order.id) ? (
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
                                  <span className="text-xs font-medium">
                                    Requested
                                  </span>
                                </div>
                              ) : (
                                <>
                                  <img
                                    src="/client/gold.webp"
                                    className="w-[14px] h-[10px] flex-shrink-0"
                                  />
                                  <input
                                    type="number"
                                    min="0"
                                    step="0.01"
                                    placeholder="Gold amount…"
                                    value={priceRequestInputs[order.id] ?? ""}
                                    onChange={(e) =>
                                      setPriceRequestInputs((prev) => ({
                                        ...prev,
                                        [order.id]: e.target.value,
                                      }))
                                    }
                                    className="w-24 px-2 py-1 text-xs rounded border border-[#4b3d22] bg-black/40 text-amber-100 placeholder-[#7a6040] focus:outline-none focus:border-amber-600/60"
                                  />
                                  <DAoCButton
                                    type="ingame"
                                    size="sm"
                                    disabled={
                                      sendingRequestId === order.id ||
                                      !priceRequestInputs[order.id] ||
                                      parseFloat(
                                        priceRequestInputs[order.id] ?? "0",
                                      ) <= 0
                                    }
                                    onClick={() =>
                                      handleSendPriceRequest(order.id)
                                    }
                                  >
                                    {sendingRequestId === order.id
                                      ? "Sending…"
                                      : "Request"}
                                  </DAoCButton>
                                </>
                              )}
                            </div>
                          </div>
                        );
                      },
                    )}
                  </div>
                )}

                {/* Keep Reforging tab */}
                {ordersTab === "keepReforge" && (
                  <div className="flex-1 overflow-y-auto min-h-0 px-1 pt-1">
                    {keepReforgeLoading && keepReforgeOrders.length === 0 && (
                      <div className="flex items-center justify-center h-16 text-neutral-500 text-xs">
                        Loading...
                      </div>
                    )}
                    {!keepReforgeLoading && keepReforgeOrders.length === 0 && (
                      <div className="flex items-center justify-center h-16 text-neutral-500 text-xs text-center px-4">
                        No keep reforge orders need this craft.
                      </div>
                    )}
                    {keepReforgeOrders.map((order) => {
                      const requiredSkillValue = Math.max(
                        1,
                        order.itemLevel * 20,
                      );
                      const rewardLabel = getKeepReforgeRewardLabel(order);
                      return (
                        <div
                          key={order.orderId}
                          className="mx-1 mb-2 border border-[#4b3d22] bg-black/35"
                        >
                          <div className="flex items-start gap-2 px-3 pt-2.5 pb-2 border-b border-[#4b3d22]">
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
                              <div className="text-sm font-semibold text-neutral-100 truncate">
                                {order.itemName}
                              </div>
                              <div className="text-[10px] text-neutral-500 mt-0.5">
                                for {order.ownerName}
                              </div>
                            </div>
                            {order.canStart && (
                              <DAoCButton
                                type="ingame"
                                size="sm"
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
                              </DAoCButton>
                            )}
                          </div>
                          <div className="px-3 py-2 space-y-1 text-xs">
                            <div className="flex items-start justify-between gap-3">
                              <span className="text-neutral-500">
                                Materials
                              </span>
                              <span className="text-neutral-200 text-right">
                                {getKeepReforgeMaterialsLabel(order)}
                              </span>
                            </div>
                            <div className="flex items-start justify-between gap-3">
                              <span className="text-neutral-500">Keep</span>
                              <span className="text-neutral-200 text-right">
                                {order.keepName}
                              </span>
                            </div>
                            <div className="flex items-start justify-between gap-3">
                              <span className="text-neutral-500">Craft</span>
                              <span className="text-neutral-400 text-right">
                                {order.requiredCraftSkillName}{" "}
                                {requiredSkillValue}
                              </span>
                            </div>
                            {rewardLabel && (
                              <div className="flex items-start justify-between gap-3">
                                <span className="text-neutral-500">Reward</span>
                                <span className="text-[#d7c06a] text-right">
                                  {rewardLabel}
                                </span>
                              </div>
                            )}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}

                {/* Accepted Orders tab */}
                {ordersTab === "mine" && (
                  <div className="flex-1 overflow-y-auto min-h-0">
                    {myOrdersLoading && myAssigned.length === 0 && (
                      <div className="flex items-center justify-center h-16 text-neutral-500 text-xs">
                        Loading…
                      </div>
                    )}
                    {!myOrdersLoading && myAssigned.length === 0 && (
                      <div className="flex items-center justify-center h-16 text-neutral-500 text-xs">
                        No accepted orders.
                      </div>
                    )}
                    {myAssigned.map((order: any) => {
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
                      return (
                        <div
                          key={order.id}
                          className="mx-1 mt-2 border border-[#4b3d22] bg-black/35"
                        >
                          <div className="flex items-start justify-between px-3 pt-2.5 pb-1 border-b border-[#4b3d22]">
                            <div className="flex-1 min-w-0 pr-2">
                              <div className="text-sm font-semibold text-neutral-100">
                                {displayName}
                                {minQ ? (
                                  <span className="ml-1 text-xs text-neutral-400 font-normal">
                                    min {minQ}%
                                  </span>
                                ) : null}
                              </div>
                              <div className="text-[10px] text-neutral-500 mt-0.5">
                                for {order.ordererName ?? order.orderer_name}
                              </div>
                            </div>
                            {(order.totalEscrowed ??
                              order.total_escrowed ??
                              0) > 0 && (
                              <div className="flex flex-col items-end gap-0.5 shrink-0">
                                <div className="text-[10px] text-neutral-500">
                                  You earn
                                </div>
                                <DAoCGold
                                  price={
                                    order.totalEscrowed ?? order.total_escrowed
                                  }
                                />
                              </div>
                            )}
                          </div>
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
                                    <div className="text-xs text-neutral-300">
                                      {gemName}
                                    </div>
                                  </div>
                                );
                              })}
                            </div>
                          )}
                          <div className="px-3 pb-2 pt-1 flex justify-end gap-2">
                            <DAoCButton
                              type="ingame"
                              size="sm"
                              onClick={() => handleCraftOrder(order)}
                            >
                              Craft
                            </DAoCButton>
                            <DAoCButton
                              type="ingame"
                              size="sm"
                              disabled={fulfillingId === order.id}
                              onClick={() => handleFulfill(order.id)}
                            >
                              {fulfillingId === order.id
                                ? "Fulfilling…"
                                : "Fulfill"}
                            </DAoCButton>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            )}
            {/* ── Normal right-panel content ────────────────────────────── */}
            {!showOrdersPanel && (
              <>
                <div className="flex-1 min-h-0 p-3 flex flex-col text-white overflow-hidden">
                  {craftQueue.length > 0 ? (
                    <div className="flex flex-col h-full">
                      <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                        <div className="text-left mb-2 text-sm flex-shrink-0">
                          Queue ({craftQueue.length}/10 items):
                          {appConfig?.flags?.includes(
                            AppConfigFlag.DebugCraft,
                          ) && (
                            <span className="select-text">
                              {craftQueue.map((a) => a.item.id_nb).join(", ")}
                            </span>
                          )}
                        </div>
                        <DAoCButtonSmall
                          onClick={() => clearQueue()}
                          className="px-2 py-1 baseButton text-xs flex items-center justify-center"
                          title="Clear Queue"
                        >
                          Clear Queue
                        </DAoCButtonSmall>
                      </div>
                      <div className="flex overflow-x-auto gap-2 pb-2">
                        {craftQueue.map((queueItem, index) => (
                          <div
                            key={index}
                            className="flex justify-start items-center text-white mb-2 flex-shrink-0"
                          >
                            <div className="text-xs w-4 text-center">
                              {index + 1}.
                            </div>
                            <Tooltip
                              classNames={{
                                root: "pop-in pointer-events-none",
                              }}
                              destroyTooltipOnHide={true}
                              align={{ points: ["br", "bl"] }}
                              trigger={["hover"]}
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
                                    0.675,
                                    iconVersion,
                                  ),
                                }}
                                className="rounded-lg cursor-pointer border border-transparent w-[24px] h-[24px]"
                              ></div>
                            </Tooltip>
                            <DAoCButtonSmall
                              onClick={() => removeFromQueue(index)}
                              className="text-red-400 hover:text-red-300 text-xs w-4 h-4 flex items-center justify-center"
                              title="Remove from queue"
                            >
                              ×
                            </DAoCButtonSmall>
                          </div>
                        ))}
                      </div>
                      <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                        <div className="text-left text-sm">
                          Total Ingredients:
                        </div>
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
                            )} flex justify-start items-center rounded-md h-[48px]`}
                          >
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  ingredient?.info?.model || 1,
                                  1.5,
                                  iconVersion,
                                ),
                              }}
                              className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                            ></div>

                            <div className="text-left pl-1 leading-none rounded-md bg-neutral-800 border border-black h-[48px] flex justify-center items-start flex-col flex-1 min-w-0 overflow-hidden">
                              <div className="ysabeauBold text-xs truncate w-full text-btgold">
                                {ingredient.info?.name}
                              </div>
                              <div className="w-full flex justify-between items-center">
                                <div
                                  className={`text-xs ${ingredient.currentCount < ingredient.needed ? "text-red-400" : "text-btgold"}`}
                                >
                                  {ingredient.currentCount}/{ingredient.needed}
                                </div>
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
                  ) : (
                    selectedItem && (
                      <div className="flex flex-col h-full">
                        {/* TOP HALF: crafted item display */}
                        <div className="flex-1 flex flex-col items-center justify-end min-h-0 pb-16">
                          {appConfig?.flags?.includes(
                            AppConfigFlag.DebugCraft,
                          ) && (
                            <div className="text-xs text-neutral-500 select-text mb-1">
                              {selectedItem.id_nb}
                            </div>
                          )}
                          <Tooltip
                            overlayClassName="pop-in pointer-events-none"
                            destroyTooltipOnHide={true}
                            placement="top"
                            trigger={["hover"]}
                            overlay={
                              <ItemTooltip
                                playerLevel={playerInfo?.level || 1}
                                showIcon={false}
                                item={selectedItem.item}
                              />
                            }
                          >
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  selectedItem?.item?.model,
                                  2,
                                  iconVersion,
                                ),
                              }}
                              className="rounded-lg cursor-pointer border border-neutral-600 w-[64px] h-[64px]"
                            ></div>
                          </Tooltip>
                          <div className="relative text-lg w-full px-6 mt-3">
                            <div className="relative bg-neutral-800/60 h-9 z-0 w-full rounded-md">
                              <div
                                className="absolute inset-0 bg-blue-500 bg-opacity-50 h-full rounded-md"
                                style={{ width: percentage + "%" }}
                              ></div>
                            </div>
                            <div className="absolute inset-0 px-6 z-10 flex items-center justify-center ysabeauBold text-btgold">
                              {countToCraft > 1 ? `${countToCraft}x ` : ""}
                              {selectedItem.name}
                            </div>
                          </div>
                        </div>
                        {/* BOTTOM HALF: ingredients */}
                        <div className="flex-1 flex flex-col min-h-0 border-t border-neutral-800/50 pt-2">
                          <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                            <div className="text-left text-sm text-btgold">
                              Ingredients:
                            </div>
                            <DAoCGold price={totalIngredientsPrice || 0} />
                          </div>
                          <div className="grid grid-cols-2 gap-1 content-start overflow-y-auto min-h-0">
                            {selectedRecipe?.ingredients.map((ingredient) => (
                              <div
                                key={ingredient.id_nb}
                                className={`${getIngredientClassName(
                                  ingredient,
                                )} flex justify-start items-center rounded-md h-[48px]`}
                              >
                                <div
                                  style={{
                                    background: getItemImageUrl2(
                                      ingredient?.info?.model || 1,
                                      1.5,
                                      iconVersion,
                                    ),
                                  }}
                                  className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                ></div>

                                <div className="text-left pl-1 leading-none rounded-md bg-neutral-800 border border-black h-[48px] flex justify-center items-start flex-col flex-1 min-w-0 overflow-hidden">
                                  <div className="ysabeauBold text-xs truncate w-full text-btgold">
                                    {ingredient.info?.name}
                                  </div>
                                  <div className="w-full flex justify-between items-center">
                                    <div
                                      className={`text-xs ${ingredient.currentCount < ingredient.needed ? "text-red-400" : "text-btgold"}`}
                                    >
                                      {ingredient.currentCount}/
                                      {ingredient.needed}
                                    </div>
                                    <DAoCGold
                                      price={
                                        (ingredient.info?.price || 0) *
                                        (ingredient.needed -
                                          ingredient.currentCount)
                                      }
                                    />
                                  </div>
                                </div>
                              </div>
                            ))}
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
                        {/* end bottom half */}
                      </div>
                    )
                  )}
                </div>
                <div className="flex justify-end items-center w-full px-3 pb-2 relative shrink-0">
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
                      className="absolute w-[300px] left-[80px] bottom-[65px] text-sm rounded-md bg-neutral-800 border border-neutral-600 px-4 py-2"
                    >
                      <div className="text-red-500">{buyError}</div>
                    </div>
                  )}
                  <div className=" flex justify-start items-center">
                    <button
                      className=""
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
                        className="w-6 h-6"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M15.75 19.5 8.25 12l7.5-7.5"
                        />
                      </svg>
                    </button>
                    <input
                      //onFocus={() => setWindowHasFocus(true)}
                      //onBlur={() => setWindowHasFocus(false)}
                      onChange={(e) => setCountToCraft(e.target.valueAsNumber)}
                      value={countToCraft}
                      type="number"
                      min={1}
                      max={999}
                      className="w-[40px] text-center text-btgold bg-neutral-600 border border-[#ac9f93] active:outline-none outline-none"
                    />
                    <button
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
                        className="w-6 h-6"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="m8.25 4.5 7.5 7.5-7.5 7.5"
                        />
                      </svg>
                    </button>
                    <button
                      onClick={onClickMax}
                      className="ml-2 px-2 py-1 bg-neutral-700 hover:bg-neutral-600 border border-neutral-500 rounded text-xs text-btgold"
                      title="Set to maximum craftable amount"
                    >
                      Max
                    </button>
                  </div>
                  <div className="ml-4 flex flex-col gap-1">
                    <button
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
                      className="px-4 py-1 baseButton text-xs text-btgold"
                      title="Buy only what you are missing from your inventory"
                    >
                      Buy Missing
                    </button>
                    <button
                      disabled={craftQueue.length === 0 && !selectedRecipe}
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
                      className="px-4 py-1 baseButton text-xs text-btgold"
                      title="Buy the full required amount regardless of inventory"
                    >
                      Buy
                    </button>
                  </div>
                  <DAoCButton
                    disabled={!isBuyButtonDisabled}
                    onClick={() => onClickCraft()}
                    className="ml-4 w-32"
                  >
                    {isProcessingQueue
                      ? "Cancel Queue"
                      : craftQueue.length > 0
                        ? "Craft Queue"
                        : craftingItem
                          ? "Cancel"
                          : "Craft"}
                  </DAoCButton>
                </div>
              </>
            )}
          </div>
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
