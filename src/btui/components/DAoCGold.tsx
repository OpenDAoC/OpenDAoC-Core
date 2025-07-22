import { useMemo } from "react";



interface Props {
    price: number;
    includeText?: boolean;
}

function convertPriceToMetals(price: number) {
    const PLATINUM_VALUE = 10_000_000;
    const GOLD_VALUE = 10000;
    const SILVER_VALUE = 100;

    // Calculate the amount of platinum
    const platinum = Math.floor(price / PLATINUM_VALUE);
    // Update price by subtracting the value of platinum
    price %= PLATINUM_VALUE;

    // Calculate the amount of gold
    const gold = Math.floor(price / GOLD_VALUE);
    // Update price by subtracting the value of gold
    price %= GOLD_VALUE;

    // Calculate the amount of silver
    const silver = Math.floor(price / SILVER_VALUE);

    price %= SILVER_VALUE;

    const copper = price;
    return { platinum, gold, silver, copper };
}


export default function DAoCGold({ price, includeText }: Props) { 
 

    const metals = useMemo(() => convertPriceToMetals(price), [price]);
    console.log(`price ${price}`, metals);

    return (
        <div className='flex justify-start items-center gap-px'>
            {metals.platinum > 0 && (
                <>
                    <div>{metals.platinum}</div>
                    <img src="/client/platinum.png" className='w-[18px] mt-1 h-[12px] mr-[4px]' />
                </>
            )}

            {metals.gold > 0  && (
                <>
                    <div>{metals.gold}</div>
                    <img src="/client/gold.png" className='w-[18px] mt-1 h-[12px] mr-[4px]' />
                </>
            )}

            {metals.silver > 0  && (
                <>
                    <div>{metals.silver}</div>
                    <img src="/client/silver.png" className='w-[18px] mt-1 h-[12px] mr-[4px]' />
                </>
            )}

            {(metals.copper > 0 || price === 0) && (
                <>
                    <div>{metals.copper}</div>
                    <img src="/client/copper.png" className='w-[18px] mt-1 h-[12px] mr-[4px]' />
                </>
            )}
            {includeText && (<div className="ysabeauBold">MONEY</div>)}
        </div>
    )

}
