import { useEffect, useState } from "react";
import { InventoryItem } from "../btui/auctionhouse";
import { getInventoryItems } from "../btui/api/inventory";
import { MessageType } from "../websockets/MessageType";
import { listen } from "@tauri-apps/api/event";
import { errorReportingService } from "../services/errorReportingService";
import { isTauri } from "../http/http";
//import { Update } from "@tauri-apps/plugin-updater";

let cachedInventory: InventoryItem[] = [];
export function usePlayerInventory() {
    const [items, setItems] = useState<InventoryItem[]>(cachedInventory);
    const [error, setError] = useState<string>("");

    useEffect(() => {
        console.log("[Hooks: Inv] getInventoryItems useEffect");
        refetch();

        // Set up listener for websocket messages
        if (isTauri) {
            // Tauri implementation
            const unlisten = listen("websocketmessage", (message: any) => {
                if (message.payload.Type === MessageType.PartialInventoryUpdate) {
                    handlePartialInventoryUpdate(message.payload.Data);
                }
            });

            return () => {
                unlisten.then((unlistenFn) => unlistenFn());
            };
        } else {
            // Web implementation using custom events
            const handleWebSocketMessage = (event: Event) => {
                const customEvent = event as CustomEvent;
                const message = customEvent.detail;
                if (message.Type === MessageType.PartialInventoryUpdate) {
                    handlePartialInventoryUpdate(message.Data);
                }
            };

            window.addEventListener("websocketmessage", handleWebSocketMessage);

            return () => {
                window.removeEventListener("websocketmessage", handleWebSocketMessage);
            };
        }
    }, []);

    const refetch = async () => {
        const { items, error } = await getInventoryItems();
        console.log("[Hooks: Inv] getInventoryItems refetch", items);
        setItems(items);
        setError(error || "");
        cachedInventory = items;
    };

    const handlePartialInventoryUpdate = (data: any[]) => {
        console.log("[Hooks: Inv] partial-inventory new items", data);

        // Process each slot update
        setItems((oldItems) => {
            console.log("[Hooks: Inv] partial was", oldItems);
            if (oldItems && oldItems.length > 1) {
                let updatedItems = [...oldItems];

                data.forEach((slotData) => {
                    try {
                        const slotIndex = slotData.slot;
                        const newItem = slotData.item;

                        let existingItem = oldItems.find((a) => a.slot === slotIndex);
                        if (!newItem && existingItem) {
                            console.log("[Hooks: Inv] Removed existing item", existingItem);
                            updatedItems = updatedItems.filter(
                                (a) => a.objectId !== existingItem!.objectId,
                            );
                        } else if (!newItem) {
                        } else {
                            // Add or update the item
                            // Find if we already have this item by its objectId (if available)
                            if (newItem.objectId) {
                                const existingItemIndex = updatedItems.findIndex(
                                    (item) => item.objectId === newItem.objectId,
                                );

                                if (existingItemIndex !== -1) {
                                    // Update existing item
                                    const old = updatedItems[existingItemIndex];
                                    updatedItems[existingItemIndex] = newItem;
                                    console.log("[Hooks: Inv] partial-inventory updated", {
                                        old,
                                        new: newItem,
                                    });
                                } else {
                                    // Add new item
                                    updatedItems.push(newItem);
                                    console.log("[Hooks: Inv] partial-inventory added", newItem);
                                }
                            } else {
                                // If we can't identify the item uniquely, just add it
                                updatedItems.push(newItem);
                            }
                        }
                    } catch (e: any) {
                        console.error("[Hooks: PlyInv] usePlayerInventory error", e);
                        errorReportingService.reportReactError(e, {
                            componentStack: "usePlayerInventory",
                        });
                    }
                });
                return updatedItems;
            } else {
                return [];
            }
        });
    };

    return {
        inventoryItems: items,
        inventoryError: error,
        refetchInventory: refetch,
    };
}
