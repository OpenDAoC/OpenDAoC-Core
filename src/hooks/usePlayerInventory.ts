import { useEffect, useState } from 'react'
import { InventoryItem } from '../btui/auctionhouse';
import { getInventoryItems } from '../btui/api/inventory';

let cachedInventory: InventoryItem[] = [];
export function usePlayerInventory() {

  const [items, setItems] = useState<InventoryItem[]>(cachedInventory);
  const [error, setError] = useState<string>("");
  useEffect(() => {
    refetch();
  }, []);

  const refetch = async() => {
    const { items, error } = await getInventoryItems();
    console.log("woop item list", items);
    setItems(items);
    setError(error || "");
    cachedInventory = items;
  }

  return {
    inventoryItems: items,
    inventoryError: error,
    refetchInventory: refetch
  }

}