
import { useEffect, useState } from "react";
import { eDamageType, eObjectType, getConLevel, getItemImageUrl2, getPropertyLineText } from "../../util";
import { InventoryItem } from "../auctionhouse";
import { EnhancePreview, EnhancementError, ItemToEnhance } from "../enhance";


interface Props {
    preview: EnhancePreview;
}
export default function EnhanceMaterialTooltip({ preview }: Props) {


    if (!preview) {
        return (<></>)
    }
    let errorMessage = "";
    if (preview.barsCount < preview.barsNeeded) {
        errorMessage = `You need ${preview.barsNeeded} ${preview.name} to enhance this item.`
    }
    if (errorMessage) {

        return (
            <div className="flex justify-start items-start easyFont pointer-events-none text-red-500 bg-neutral-900 border border-neutral-700 p-2">
                {errorMessage}
            </div>
        )
    }
    return null;

}
