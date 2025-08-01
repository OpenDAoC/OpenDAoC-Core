import { ItemToEnhance } from "../enhance";


interface Props {
    item: ItemToEnhance;
    playerCrafterName: string;
}
export default function EnhanceItemTooltip({ item }: Props) {


    if (!item) {
        return (<></>)
    }
    let errorMessage = item?.enhancementError;// "You can't enhance this item.";
    if (errorMessage && item?.enhancementError) {

        return (
            <div className="flex justify-start items-start easyFont pointer-events-none text-red-500 bg-neutral-900 border border-neutral-700 p-2">
                {errorMessage}
            </div>
        )
    }
    return null;

}
