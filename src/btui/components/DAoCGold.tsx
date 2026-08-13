import { useMemo } from "react";

interface Props {
  price: number;
  includeText?: boolean;
  small?: boolean;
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

export default function DAoCGold({ price, includeText, small }: Props) {
  const metals = useMemo(() => convertPriceToMetals(price), [price]);
  const imgClass = small
    ? "w-[13px] h-[9px] mr-[3px] shrink-0"
    : "w-[18px] mt-1 h-[12px] mr-[4px] shrink-0";

  // Amount and coin stay one unshrinkable unit so a tight column wraps or
  // widens instead of clipping the leading denomination.
  const metal = (amount: number, coin: string) => (
    <span className="flex shrink-0 items-center">
      <span>{amount}</span>
      <img src={`/client/${coin}.webp`} className={imgClass} />
    </span>
  );

  return (
    <div className="flex justify-start items-center gap-px">
      {metals.platinum > 0 && metal(metals.platinum, "platinum")}
      {metals.gold > 0 && metal(metals.gold, "gold")}
      {metals.silver > 0 && metal(metals.silver, "silver")}
      {(metals.copper > 0 || price === 0) && metal(metals.copper, "copper")}
      {includeText && <div className="ysabeauBold">MONEY</div>}
    </div>
  );
}
