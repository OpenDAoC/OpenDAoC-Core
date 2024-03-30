
import { useEffect, useState } from "react";
import { eDamageType, eObjectType, getConLevel, getItemImageUrl2, getPropertyLineText } from "../../util";
import { InventoryItem } from "../auctionhouse";
import { EnhancementError, ItemToEnhance } from "../enhance";


interface Props {
    item: ItemToEnhance;
    playerCrafterName: string;
}
export default function EnhanceItemTooltip({ item, playerCrafterName }: Props) {


    if (!item) {
        return (<></>)
    }
    let errorMessage = "You can't enhance this item.";
    switch (item.enhancementError) {
        case EnhancementError.TooPowerful:
            errorMessage = "This item is too high level for you to enhance.";
            break;
        case EnhancementError.NotTrained:
            errorMessage = `You need to be a ${item.itemCraftName} to enhance this item.`;
            break;
        case EnhancementError.AlreadyHasProc:
            errorMessage = `This item already has a proc.`;
            break;
        case EnhancementError.AlreadyEnhanced:
            errorMessage = `This item has already been enhanced by a ${playerCrafterName}.`;
            break;
    }
    if (errorMessage && item.enhancementError) {

        return (
            <div className="flex justify-start items-start easyFont pointer-events-none text-red-500 bg-neutral-900 border border-neutral-700 p-2">
                {errorMessage}
            </div>
        )
    }
    return null;

}
