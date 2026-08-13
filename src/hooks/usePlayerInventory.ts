import { useCallback, useEffect, useState } from "react";
import { InventoryItem } from "../btui/auctionhouse";
import { getInventoryItems } from "../btui/api/inventory";
import { MessageType } from "../websockets/MessageType";
import { listen } from "../runtime";
import { errorReportingService } from "../services/errorReportingService";
import { isTauri } from "../http/http";
import { useListen } from "./useListen";
import { usePlayerInfo } from "../btui/components/PlayerInfoProvider";
import { useCharacterChange } from "../btui/hooks/useCharacterChange";

let cachedInventory: InventoryItem[] = [];
export function usePlayerInventory(includeVault: boolean = false) {
  const { playerInfo } = usePlayerInfo();
  const [items, setItems] = useState<InventoryItem[]>(cachedInventory);
  const [error, setError] = useState<string>("");

  const isSlotInActiveView = (slot: number) => {
    const isBackpackSlot = slot >= 40 && slot <= 79;
    const isVaultSlot = slot >= 110 && slot <= 149;
    return includeVault ? isVaultSlot : isBackpackSlot;
  };

  useEffect(() => {
    console.log("[Hooks: Inv] getInventoryItems useEffect");
    setItems([]);
    if (playerInfo?.name) void refetch();
  }, [includeVault, playerInfo?.name]);
  const handlebtwebsocketmessage = (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type === MessageType.PartialInventoryUpdate) {
      console.log("[Hooks: Inv] partial inventory update received");
      const data = message.Data;

      // Process each slot update
      setItems((oldItems) => {
        if (oldItems) {
          let updatedItems = [...oldItems];

          data.forEach((slotData: any) => {
            try {
              const slotIndex = slotData.slot;
              const newItem = slotData.item;

              if (!isSlotInActiveView(slotIndex)) {
                return;
              }

              const existingItemIndex = updatedItems.findIndex(
                (a) => a.slot === slotIndex,
              );

              if (!newItem && existingItemIndex !== -1) {
                // Remove item from this slot
                updatedItems.splice(existingItemIndex, 1);
              } else if (newItem) {
                // Add or update the item
                if (existingItemIndex !== -1) {
                  // Update existing item at this slot
                  const old = updatedItems[existingItemIndex];
                  updatedItems[existingItemIndex] = newItem;
                } else {
                  // Add new item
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
    }
  };
  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  // BTUI windows are hidden rather than unmounted on logout, so the mount-time
  // fetch above never re-runs for a new character. Without this the partial
  // updates below merge the new character's slots into the previous
  // character's list, leaving untouched slots showing the wrong items.
  useCharacterChange(() => {
    setItems([]);
    void refetch();
  });

  /*
  useEffect(() => {
    console.log("[Hooks: Inv] getInventoryItems useEffect");
    refetch();

    // Set up listener for websocket messages
    if (isTauri) {
      // Tauri implementation
      const unlisten = listen("websocketmessage", (message: any) => {
        if (message.payload.Type === MessageType.PartialInventoryUpdate) {
          return;

          console.log("handlePartialInventoryUpdate");
          const data = message.payload.Data;
          console.log("[Hooks: Inv] partial-inventory new items", data);

          // Process each slot update
          setItems((oldItems) => {
            console.log("[Hooks: Inv] partial was", oldItems);
            
            const json = JSON.stringify(oldItems);
            const bytes = new TextEncoder().encode(json).length;
            const oldItemsSize = bytes / (1024 * 1024);
            console.log("[Hooks: Inv] oldItemsSize", oldItemsSize);

            if (oldItems && oldItems.length > 1) {
              let updatedItems = [...oldItems];

              data.forEach((slotData: any) => {
                try {
                  const slotIndex = slotData.slot;
                  const newItem = slotData.item;

                  const existingItemIndex = updatedItems.findIndex(
                    (a) => a.slot === slotIndex
                  );

                  if (!newItem && existingItemIndex !== -1) {
                    // Remove item from this slot
                    console.log("[Hooks: Inv] Removed existing item", updatedItems[existingItemIndex]);
                    updatedItems.splice(existingItemIndex, 1);
                  } else if (newItem) {
                    // Add or update the item
                    if (existingItemIndex !== -1) {
                      // Update existing item at this slot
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
       
        }
      };

      window.addEventListener("websocketmessage", handleWebSocketMessage);

      return () => {
        window.removeEventListener("websocketmessage", handleWebSocketMessage);
      };
    }
  }, []);8
  */

  // The server answers with { success: false, error: "no player found" } while
  // the account sits at character select, and the request itself can fail
  // outright. Neither shape carries an items array, so both are treated as an
  // empty inventory rather than pushed into state as undefined.
  const refetch = useCallback(async () => {
    try {
      const response = await getInventoryItems(includeVault);
      console.log("[Hooks: Inv] getInventoryItems refetch", response);
      const items = Array.isArray(response?.items) ? response.items : [];
      setItems(items);
      setError(response?.error || "");
    } catch (e: any) {
      console.error("[Hooks: Inv] getInventoryItems failed", e);
      setItems([]);
      setError(e?.message || "Failed to load inventory.");
    }
  }, [includeVault]);

  return {
    inventoryItems: items,
    inventoryError: error,
    refetchInventory: refetch,
  };
}
