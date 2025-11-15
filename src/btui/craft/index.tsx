import { useEffect, useMemo, useState } from "react";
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

import "react-toastify/dist/ReactToastify.css";
import { useInterval } from "../../hooks/useInterval";
import { buyIngredients, craftItem } from "../api/inventory";
import { changeCraftSkill, PlayerInfo } from "../api/player";
import ItemTooltip from "../components/ItemTooltip";
import Tooltip from "rc-tooltip";
import { Menu, MenuButton, MenuItems, MenuItem } from "@headlessui/react";
import { httpPost } from "../../http/http";
import { CONFIG } from "../../config";
import { InventoryItem } from "../auctionhouse";
import { useQuery } from "@tanstack/react-query";
import DAoCGold from "../components/DAoCGold";
import { useClientStore } from "../../store/clientStore";
import craftCategories from "../../data/craft_categories.json";
import DAoCButtonSmall from "../components/DAoCButtonSmall";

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
}
function Craft({
    chosenCraftSkill,
    setChosenCraftSkill,
    inventoryItems,
    refetchInventory,
    playerInfo,
    updatePlayerInfo,
}: Props) {
    const [selectedItem, setSelectedItem] = useState<CraftRecipe | undefined>(undefined); //craftData[0]);
    const [countToCraft, setCountToCraft] = useState<number>(1);
    
    // Queue system state
    const [craftQueue, setCraftQueue] = useState<Array<{item: CraftRecipe, count: number}>>([]);
    const [isProcessingQueue, setIsProcessingQueue] = useState<boolean>(false);
    const [currentQueueIndex, setCurrentQueueIndex] = useState<number>(-1);
    const [queueProgress, setQueueProgress] = useState<number>(0);

    const [percentage, setPercentage] = useState<number>(0);

    const [craftingItem, setCraftingItem] = useState<any>(null);
    const [buyError, setBuyError] = useState<string>("");
    const [openedCategories, setOpenedCategories] = useState<string[]>([]);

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
            const cachedCraftRecipes = JSON.parse(localStorage.getItem(cacheKey) || "{}");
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
        const response: any = await httpPost(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/craft/recipes`,
            {
                type: chosenCraftSkill,
                realm: playerInfo?.realm,
            },
        );

        console.log("craftRecipes response", response);
        console.log(`[Craft] cache no response ${cacheKey}, resp: ${JSON.stringify(response)}`);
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

    const { data: manualCraftCategories, refetch: refetchManualCraftCategories } = useQuery({
        queryKey: [`manualCraftCategories`],
        queryFn: async () => {
            return craftCategories as ManualCraftCategories;
        },
        enabled: !!playerInfo,
        staleTime: 120000,
    });

    /*
  const [, setNumber] = useState<string>("defaultnumb?? how.");
  useEffect(() => {
    console.log("[Craft] Craft grabbing initial info");
    console.log("[Craft] Craft grabbing initial info");
    console.log("[Craft] Craft grabbing initial info");
    console.log("[Craft] Craft grabbing initial info");
    console.log("[Craft] Craft grabbing initial info");
    console.log("[Craft] Craft grabbing initial info");
    setNumber(Math.random().toString().substring(2, 7));
    updatePlayerInfo();
  
    //customizeTauriWindow();
  }, []);*/

    const getCraftSkill = () => {
        if (!chosenCraftSkill) return "";
        console.log(`[Craft] getCraftSKill:  ${JSON.stringify(playerInfo)}`);
        //
        switch (chosenCraftSkill) {
            case eCraftingSkill.ArmorCrafting:
                return playerInfo?.craftSkills["ArmorCrafting"];
            case eCraftingSkill.WeaponCrafting:
                return playerInfo?.craftSkills["WeaponCrafting"];
            case eCraftingSkill.MetalWorking:
                return playerInfo?.craftSkills["MetalWorking"];
            case eCraftingSkill.LeatherCrafting:
                return playerInfo?.craftSkills["LeatherCrafting"];
            case eCraftingSkill.SpellCrafting:
                return playerInfo?.craftSkills["SpellCrafting"];
            case eCraftingSkill.WoodWorking:
                return playerInfo?.craftSkills["WoodWorking"];
        }
        return playerInfo?.craftSkills[eCraftingSkill[chosenCraftSkill]] || 1;
    };

    const parentCraftCategories = useMemo(() => {
        if (!playerInfo) {
            console.log("[Craft] parentCraftCategories - No player info yet");
            return [];
        }
        if (!inventoryItems) {
            console.log("[Craft] parentCraftCategories - No inventory items yet");
            return [];
        }
        if (!craftRecipes) {
            console.log("[Craft] parentCraftCategories - No craft recipes yet");
            return [];
        }

        console.log("[Craft] parentCraftCategories - updating");

        /*
    lets have a file called craft_categories.json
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
        /*
          const doesExist = await exists("config.json", { baseDir: BaseDirectory.Resource });
          const manualCategoriesTxt = await readTextFile("config.json", { baseDir: fs.BaseDirectory.Resource });
          
          const conf = JSON.parse(contents)*/

        const playerCraftSkill = getCraftSkill();
        const cd = craftRecipes.recipes?.filter((a) => a.skill <= playerCraftSkill + 100);
        if (!selectedItem) {
            setSelectedItem(cd[0]);
        }

        const playerRealmStr = getRealmName(playerInfo?.realm || 0);
        console.log("[Craft] cdcd", cd);
        let categories: CraftCategory[] = [
            {
                items: cd,
                name: "All",
            },
        ];
        cd.sort((a, b) => a.skill - b.skill);
        console.log("[Craft] -------");
        console.log("[Craft] manualCraftCategories", manualCraftCategories);

        const fullChosenCraftSkill = craftSkills.find((a) => a.value === chosenCraftSkill);
        console.log("[Craft] josht fullChosenCraftSkill", fullChosenCraftSkill);
        const skillCategory = manualCraftCategories?.skillCategories?.find(
            (a: any) =>
                a.skill.toLowerCase() === fullChosenCraftSkill?.name.toLowerCase() &&
                a.realm.toLowerCase() === playerRealmStr.toLowerCase(),
        );

        console.log("[Craft] josht skillCategory", skillCategory);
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
                existingParent.lowestSkill = Math.min(existingParent.lowestSkill, item.skill);
            }
            console.log("[Craft] existingPArent", existingParent);
        }
        console.log("[Craft] localParentCategories", localParentCategories);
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
    }, [
        countToCraft,
        inventoryItems,
        playerInfo,
        chosenCraftSkill,
        craftRecipes,
        manualCraftCategories,
    ]);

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

    const getIngredientClassName = (ingredient: any) => {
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
    };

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
            buyButtonDisabled:
                ingredients.filter((a: any) => a.needed > a.currentCount).length === 0,
            selectedItem: selectedItem,
        };
    }, [selectedItem, countToCraft, inventoryItems]);

    const onBuyIngredients = async () => {
        console.log("[Craft] onBuyIngredients");
        
        // If queue has items, buy queue ingredients
        if (craftQueue.length > 0) {
            await buyQueueIngredients();
            return;
        }
        
        // Otherwise, buy ingredients for selected item
        if (!selectedRecipe) return;
        const { error } = await buyIngredients(
            selectedRecipe?.ingredients.map((a: any) => ({
                id_nb: a.id_nb,
                count: a.needed - a.currentCount,
            })),
        );
        if (error) {
            console.log("[Craft] error", error);
            console.log("[Craft] getInventoryItems onBuyIngredients Error");
            refetchInventory();
            // error(error);
            setBuyError(error);
            return;
        }
        setBuyError("");
        console.log("[Craft] getInventoryItems onBuyIngredients");
        refetchInventory();
    };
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
            await craftItem(selectedItem.id_nb, chosenCraftSkill, countToCraft);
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

        craftQueue.forEach(queueItem => {
            queueItem.item.ingredients.forEach(ingredient => {
                const existingIngredient = combinedIngredients.find(i => i.id_nb === ingredient.id_nb);
                const neededAmount = ingredient.count * queueItem.count;
                
                if (existingIngredient) {
                    existingIngredient.needed += neededAmount;
                } else {
                    const ingredientInfo = craftRecipes?.ingredients.find(i => i.id_nb === ingredient.id_nb);
                    const currentCount = inventoryItems
                        ?.filter(item => item.id_nb === ingredient.id_nb)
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

    const buyQueueIngredients = async () => {
        const missingIngredients = calculateQueueIngredients
            .filter(ing => ing.needed > ing.currentCount)
            .map(ing => ({
                id_nb: ing.id_nb,
                count: ing.needed - ing.currentCount
            }));

        if (missingIngredients.length === 0) return;

        const { error } = await buyIngredients(missingIngredients);
        if (error) {
            setBuyError(error);
            return;
        }
        
        setBuyError("");
        refetchInventory();
    };

    const processQueue = async () => {
        if (craftQueue.length === 0 || isProcessingQueue) return;
        
        setIsProcessingQueue(true);
        setCurrentQueueIndex(0);
        
        // Create a working copy of the queue
        let remainingQueue = [...craftQueue];
        
        for (let i = 0; i < remainingQueue.length; i++) {
            setCurrentQueueIndex(i);
            setQueueProgress(0);
            
            const queueItem = remainingQueue[i];
            console.log(`Processing queue item ${i + 1}/${remainingQueue.length}: ${queueItem.item.name} x${queueItem.count}`);
            
            // Simulate crafting progress
            for (let progress = 0; progress <= 100; progress += 10) {
                setQueueProgress(progress);
                await new Promise(resolve => setTimeout(resolve, 100));
            }
            
            try {
                await craftItem(queueItem.item.id_nb, chosenCraftSkill, queueItem.count);
                
                // Remove the completed item from the queue
                setCraftQueue(prevQueue => prevQueue.slice(1));
                
                await new Promise(resolve => setTimeout(resolve, 500)); // Brief pause between crafts
            } catch (error) {
                console.error(`Error crafting ${queueItem.item.name}:`, error);
                break;
            }
        }
        
        setIsProcessingQueue(false);
        setCurrentQueueIndex(-1);
        setQueueProgress(0);
        refetchInventory();
    };
    const calculateMaxCraftable = (): number => {
        if (!selectedRecipe || !selectedItem) return 1;
        
        let maxCraftable = 999; // Start with the maximum allowed
        
        for (const ingredient of selectedRecipe.ingredients) {
            const availableCount = ingredient.currentCount;
            const requiredPerCraft = selectedItem.ingredients.find(
                ing => ing.id_nb === ingredient.id_nb
            )?.count || 1;
            
            // Calculate how many times we can craft with this ingredient
            const possibleWithThisIngredient = Math.floor(availableCount / requiredPerCraft);
            
            // Take the minimum across all ingredients
            maxCraftable = Math.min(maxCraftable, possibleWithThisIngredient);
        }
        
        return Math.max(1, maxCraftable); // Ensure at least 1
    };

    const onClickMax = () => {
        const maxAmount = calculateMaxCraftable();
        setCountToCraft(maxAmount);
    };

    const getCraftItemClassName = (item: any) => {
        if (selectedItem === item) {
            return "text-white selectedCraftItem";
        }
        const delta = item.skill - getCraftSkill();
        if (delta <= -50) {
            return "daoc-gray";
        }
        if (delta <= -31) {
            return "daoc-green";
        }
        if (delta <= -11) {
            return "daoc-blue";
        }
        if (delta <= 0) {
            return "daoc-yellow";
        }
        if (delta <= 19) {
            return "daoc-orange";
        }
        if (delta <= 49) {
            return "daoc-red";
        }
        return "daoc-purple";

        return item.skill >= getCraftSkill() + 15 ? "text-red-900" : "text-white";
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

    if (!playerInfo) return <div></div>;
    if (parentCraftCategories?.length === 0) return <div></div>;

    const totalIngredientsPrice = selectedRecipe?.ingredients
        .filter((a) => a.needed > a.currentCount)
        .reduce((acc, a) => acc + (a.info?.price || 0) * (a.needed - a.currentCount), 0);

    return (
        <div className="w-full" id={chosenCraftSkill.toString() ?? "nocraftmm"}>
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
                                <div className="text-lg font-bold ysabeauBold" onClick={() => {
                                    refetchManualCraftCategories();
                                    refetchInventory();
                                }}>Craft</div>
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
                                                            onClick={() =>
                                                                setChosenCraftSkill(skill.name)
                                                            }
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
                                        {getCraftSkill()}/1100
                                    </div>
                                    <div
                                        className="absolute inset-0 redbar h-6"
                                        style={{ width: (getCraftSkill() / 1100) * 100 + "%" }}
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
                                <img src="/client/alchemy.jpg" className="w-10 h-10" />
                                <div>Alchemy</div>
                            </button>
                            <button
                                onClick={() => onChangeCraftSkill(eCraftingSkill.ArmorCrafting)}
                                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
                            >
                                <img src="/client/armorcraft.jpg" className="w-10 h-10" />
                                <div>Armorcraft</div>
                            </button>
                            <button
                                onClick={() => onChangeCraftSkill(eCraftingSkill.Fletching)}
                                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
                            >
                                <img src="/client/fletching.jpg" className="w-10 h-10" />
                                <div>Fletching</div>
                            </button>
                            <button
                                onClick={() => onChangeCraftSkill(eCraftingSkill.SpellCrafting)}
                                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
                            >
                                <img src="/client/spellcrafting.jpg" className="w-10 h-10" />
                                <div>Spellcrafting</div>
                            </button>
                            <button
                                onClick={() => onChangeCraftSkill(eCraftingSkill.Tailoring)}
                                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
                            >
                                <img src="/client/tailoring.jpg" className="w-10 h-10" />
                                <div>Tailoring</div>
                            </button>
                            <button
                                onClick={() => onChangeCraftSkill(eCraftingSkill.WeaponCrafting)}
                                className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 "
                            >
                                <img src="/client/weaponcraft.jpg" className="w-10 h-10" />
                                <div>Weaponcraft</div>
                            </button>
                        </div>
                    </div>
                </div>
            )}
            {chosenCraftSkill !== eCraftingSkill.BasicCrafting && (
                <div className="w-full h-full flex flex-col">
                    <div className="flex flex-col h-full">
                        <div
                            data-tauri-drag-region
                            className="flex overflowd-hidden justify-between items-center rounded-t-md p-2 pr-0 sticky top-0"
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
                                    className="text-lg font-bold ysabeauBold"
                                    onClick={() => {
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
                                        key={"transition-frag-craft-2"}
                                        enter="transition ease-out duration-100"
                                        enterFrom="transform opacity-0 scale-95"
                                        enterTo="transform opacity-100 scale-100"
                                        leave="transition ease-in duration-75"
                                        leaveFrom="transform opacity-100 scale-100"
                                        leaveTo="transform opacity-0 scale-95"
                                    > */}
                                    <MenuItems className="absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                                        <div className="px-1 py-1 text-white ">
                                            {craftSkills.map((skill: CraftSkill, key) => (
                                                <MenuItem
                                                    key={`${key}-${skill.name}-${skill.value}`}
                                                >
                                                    {({}) => (
                                                        <button
                                                            className="w-full mb-2 text-xs text-left hover:text-yellow-500"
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
                                    {/* </Transition> */}
                                </Menu>

                                <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md overflow-hidden">
                                    <div className="absolute inset-0 text-sm mt-px z-50">
                                        {getCraftSkill()}/1100
                                    </div>
                                    <div
                                        className="absolute inset-0 redbar h-6"
                                        style={{ width: (getCraftSkill() / 1100) * 100 + "%" }}
                                    ></div>
                                </div>
                            </div>
                        </div>
                        <div className="h-[370px] w-full overflow-y-auto text-left">
                            <input
                                //onFocus={() => setWindowHasFocus(true)}
                                //onBlur={() => setWindowHasFocus(false)}
                                className="px-2 mx-2 my-1 w-[370px] bg-neutral-800 focus:outline-none"
                                placeholder="Search for an item"
                                onChange={(e) => onSearchChange(e)}
                            />
                            {searchItemsToShow.length > 0 &&
                                searchItemsToShow.map((item: any) => (
                                    <div
                                        key={"searchitem" + item.id_nb}
                                        className="flex justify-between items-center w-[370px] px-4 py-1"
                                    >
                                        <button
                                            onClick={() => setSelectedItem(item)}
                                            className={`${getCraftItemClassName(
                                                item,
                                            )} flex-1 text-xs flex justify-start items-center`}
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
                                                        background: getItemImageUrl2(item?.model, 1),
                                                    }}
                                                    className="mr-1 rounded-lg cursor-pointer border border-transparent w-[24px] h-[24px]"
                                                ></div>
                                            </Tooltip>
                                            <div className="flex-1">{item.name}</div>
                                            <div className="text-xs text-neutral-400">{item.skill}</div>
                                        </button>
                                        <DAoCButtonSmall
                                            onClick={() => addToQueue(item, 1)}
                                            className="ml-2 px-[5px] py-[5px] baseButton text-xs flex items-center justify-center"
                                            title="Add to queue"
                                        >
                                            + Add
                                        </DAoCButtonSmall>
                                    </div>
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

                                                <button className="text-left font-bold w-[370px] px-1">
                                                    {category.name}
                                                </button>
                                            </div>
                                            {openedCategories.includes(category.name) &&
                                                category.items.map((item: CraftRecipe) => (
                                                    <div
                                                        key={item.id_nb}
                                                        className="flex justify-between items-center w-[370px] px-4 py-1"
                                                    >
                                                        <button
                                                            tabIndex={-1}
                                                            onFocus={(e) => e.target.blur()}
                                                            onClick={() => setSelectedItem(item)}
                                                            className={`${getCraftItemClassName(
                                                                item,
                                                            )} flex-1 text-sm flex justify-start items-center`}
                                                        >
                                                            <Tooltip
                                                                overlayClassName="pop-in pointer-events-none"
                                                                destroyTooltipOnHide={true}
                                                                placement="top"
                                                                trigger={["hover"]}
                                                                overlay={
                                                                    <ItemTooltip
                                                                        playerLevel={
                                                                            playerInfo?.level || 1
                                                                        }
                                                                        showIcon={false}
                                                                        item={item.item}
                                                                    />
                                                                }
                                                            >
                                                                <div
                                                                    style={{
                                                                        background: getItemImageUrl2(
                                                                            item?.item?.model,
                                                                            0.75,
                                                                        ),
                                                                    }}
                                                                    className="mr-1 rounded-lg cursor-pointer border border-transparent w-[20px] h-[20px]"
                                                                ></div>
                                                            </Tooltip>
                                                            <div className="flex-1 text-left">
                                                                {item.name.replace(
                                                                    " " + category.name,
                                                                    "",
                                                                )}
                                                            </div>
                                                            <div className="text-xs text-neutral-400 mr-2">{item.skill}</div>
                                                        </button>
                                                        <DAoCButtonSmall
                                                            onClick={() => addToQueue(item, 1)}
                                                            className="ml-2 px-1 py-1 baseButton text-xs flex items-center justify-center"
                                                            title="Add to queue"
                                                        >
                                                            + Add
                                                        </DAoCButtonSmall>
                                                    </div>
                                                ))}
                                        </div>
                                    )),
                                )}
                        </div>
                        <div className="border-t border-neutral-800 text-white h-[270px] w-full p-2 py-2 flex flex-col">
                            {craftQueue.length > 0 ? (
                                <div className="flex flex-col h-full">
                                    <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                                        <div className="text-left text-sm">Queue ({craftQueue.length}/10 items):</div>
                                        <DAoCButtonSmall
                                            onClick={() => clearQueue()}
                                            className="px-2 py-1 baseButton text-xs flex items-center justify-center" 
                                            title="Clear Queue"
                                        >
                                            Clear Queue
                                        </DAoCButtonSmall>
                                    </div>
                                    <div className="flex items-center gap-1 mb-2 h-[75px] overflow-x-auto flex-shrink-0">
                                        {craftQueue.map((queueItem, index) => (
                                            <div key={index} className="flex items-center gap-1 bg-neutral-800 rounded p-1 flex-shrink-0">
                                                <div className="text-xs text-white">{index + 1}.</div>
                                                <Tooltip
                                                    overlayClassName="pop-in pointer-events-none"
                                                    destroyTooltipOnHide={true}
                                                    placement="top"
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
                                                        1.5,
                                                    ),
                                                }}
                                                className="rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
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
                                        <div className="text-left text-sm">Total Ingredients:</div>
                                        <DAoCGold price={calculateQueueIngredients.reduce((total, ing) => total + ((ing.info?.price || 0) * Math.max(0, ing.needed - ing.currentCount)), 0)} />
                                    </div>
                                    <div className="flex justify-start content-start flex-wrap gap-1 overflow-y-auto flex-1">
                                        {calculateQueueIngredients.map((ingredient) => (
                                            <div
                                                key={ingredient.id_nb}
                                                className={`${ingredient.needed > ingredient.currentCount 
                                                    ? "bg-red-900 border-red-600" 
                                                    : "bg-green-900 border-green-600"
                                                } flex justify-start items-center rounded-md h-[48px]`}
                                            >
                                                <div
                                                    style={{
                                                        background: getItemImageUrl2(
                                                            ingredient?.info?.model || 1,
                                                            1.5,
                                                        ),
                                                    }}
                                                    className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                                ></div>

                                                <div className="text-left pl-1 leading-none rounded-md bg-neutral-800 border border-black h-[48px] flex justify-center items-start flex-col min-w-[145px]">
                                                    <div className="ysabeauBold text-xs">
                                                        {ingredient.info?.name}
                                                    </div>
                                                    <div className="w-full flex justify-between items-center">
                                                        <div className="text-xs">
                                                            {ingredient.currentCount}/
                                                            {ingredient.needed}
                                                        </div>
                                                        <DAoCGold
                                                            price={
                                                                (ingredient.info?.price || 0) *
                                                                Math.max(0, ingredient.needed - ingredient.currentCount)
                                                            }
                                                        />
                                                    </div>
                                                </div>
                                            </div>
                                        ))}
                                    </div>
                                </div>
                            ) : selectedItem && (
                                <div className="flex flex-col h-full">
                                    <div className="text-left mb-2 text-sm flex-shrink-0">
                                        Crafting:
                                        {appConfig?.flags?.includes(AppConfigFlag.DebugCraft) && (
                                            <span className="select-text">
                                                {selectedItem.id_nb}
                                            </span>
                                        )}
                                    </div>
                                    <div className="flex justify-start items-center text-white mb-2 flex-shrink-0">
                                        <div className="text-sm p-2 text-center w-12">
                                            {countToCraft}
                                        </div>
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
                                                        1.5,
                                                    ),
                                                }}
                                                className="mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                            ></div>
                                        </Tooltip>
                                        <div className="relative text-base w-[210px] whitespace-nowrap">
                                            <div
                                                className={`relative bg-neutfral-800 h-8 z-0 w-full rounded-md`}
                                            >
                                                <div
                                                    className="absolute inset-0 bg-blue-500 bg-opacity-50 h-full rounded-md"
                                                    style={{ width: percentage + "%" }}
                                                ></div>
                                            </div>
                                            <div className="absolute inset-0 pl-2 z-10 text-left ysabeauBold">
                                                <div>{selectedItem.name}</div>
                                            </div>
                                        </div>
                                    </div>
                                    <div className="w-full flex justify-between items-center mb-2 flex-shrink-0">
                                        <div className="text-left text-sm">Ingredients:</div>
                                        <DAoCGold price={totalIngredientsPrice || 0} />
                                    </div>
                                    <div className="flex justify-start content-start flex-wrap gap-1 overflow-y-auto flex-1">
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
                                                        ),
                                                    }}
                                                    className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                                ></div>

                                                <div className="text-left pl-1 leading-none rounded-md bg-neutral-800 border border-black h-[48px] flex justify-center items-start flex-col min-w-[145px]">
                                                    <div className="ysabeauBold text-xs">
                                                        {ingredient.info?.name}
                                                    </div>
                                                    <div className="w-full flex justify-between items-center">
                                                        <div className="text-xs">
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
                                </div>
                            )}
                        </div>
                    </div>
                    <div className="flex justify-end items-center w-full h-[35px] relative mt-7 mb-1">
                        {buyError && (
                            <div
                                onClick={() => setBuyError("")}
                                className="absolute w-[300px] left-[80px] top-[-55px] text-sm rounded-md bg-neutral-800 border border-neutral-600 px-4 py-2"
                            >
                                <div className="text-red-500">{buyError}</div>
                            </div>
                        )}
                        <div className=" flex justify-start items-center">
                            <button
                                className=""
                                onClick={(e) =>
                                    setCountToCraft((a) => Math.max(1, a - (e.shiftKey ? 10 : 1)))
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
                                className="w-[40px] text-center bg-neutral-600 border border-black active:outline-none outline-none"
                            />
                            <button
                                onClick={(e) =>
                                    setCountToCraft((a) => Math.min(999, a + (e.shiftKey ? 10 : 1)))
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
                                className="ml-2 px-2 py-1 bg-neutral-700 hover:bg-neutral-600 border border-neutral-500 rounded text-xs text-white"
                                title="Set to maximum craftable amount"
                            >
                                Max
                            </button>
                        </div>
                        <button
                            disabled={selectedRecipe?.buyButtonDisabled}
                            onClick={onBuyIngredients}
                            className="ml-4 px-4 py-1 baseButton text-xs"
                        >
                            Buy Ingredients
                        </button>
                        <DAoCButton
                            disabled={craftQueue.length > 0 ? false : !selectedRecipe?.buyButtonDisabled}
                            onClick={() => onClickCraft()}
                            className="ml-4 w-32"
                        >
                            {isProcessingQueue ? "Cancel Queue" : craftQueue.length > 0 ? "Craft Queue" : craftingItem ? "Cancel" : "Craft"}
                        </DAoCButton>
                    </div>
                </div>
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
