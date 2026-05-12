import { useEffect, useState } from "react";
import {
  eDamageType,
  eObjectType,
  getItemConLevel,
  getItemImageUrl2,
  getPropertyLineText,
} from "../../util";
import { InventoryItem } from "../auctionhouse";

class ItemInfo {
  typeName?: string;
  isArmor?: boolean;
  isWeapon?: boolean;
  damageType?: string;
  nameColor?: string;
}

interface Props {
  item?: InventoryItem;
  showIcon?: boolean;
  hideActions?: boolean;
  playerLevel: number;
}
export default function ItemTooltip({ item, showIcon, playerLevel }: Props) {
  const [iconUrl, setIconUrl] = useState<string>("");

  const [itemInfo, setItemInfo] = useState<ItemInfo>({
    typeName: "default",
    nameColor: "daoc-gray",
  });

  useEffect(() => {
    if (!item) return;
    let uu = getItemImageUrl2(item?.model, 2);
    setIconUrl(uu);

    let newItemInfo: ItemInfo = {
      typeName: "default",
      isArmor: false,
    };
    newItemInfo.nameColor = getItemConLevel(item.level, playerLevel);

    if (item) {
      if (
        item.object_type >= eObjectType.GenericArmor &&
        item.object_type <= eObjectType.Scale
      ) {
        newItemInfo.typeName = eObjectType[item.object_type] + " Armor";
        newItemInfo.isArmor = true;
      } else if (
        item.object_type >= eObjectType.GenericWeapon &&
        item.object_type <= eObjectType.MaulerStaff
      ) {
        let type = eObjectType[item.object_type];
        type = type.replace("Weapon", " Weapon");
        type = type.replace("HandToHand", " Hand-to-Hand");
        if (!type.includes("Weapon")) {
          type += " Weapon";
        }
        newItemInfo.typeName = type;
        newItemInfo.isArmor = false;
        newItemInfo.isWeapon = true;
        if (item.damage_type) {
          newItemInfo.damageType = eDamageType[item.damage_type];
        }
      } else {
        newItemInfo.typeName = ``; //Level ${item.level}`;
      }
      if (item.isTrash) {
        newItemInfo.typeName = "Salvage Loot";
      }
    }

    setItemInfo(newItemInfo);
  }, [item]);

  const getShieldName = (typeDamage: number) => {
    switch (typeDamage) {
      case 1:
        return "Small Shield";
      case 2:
        return "Medium Shield";
      case 3:
        return "Large Shield";
    }
  };

  if (!item) {
    return <></>;
  }

  const bonusLines: string[] = [];
  for (let i = 0; i < 10; i++) {
    const line = getPropertyLineText(i, item);
    if (line) bonusLines.push(line);
  }

  return (
    <div
      className="pointer-events-none flex items-start gap-2 text-[11px] text-neutral-100"
      style={{
        background: "rgba(10,10,10,0.97)",
        border: "1px solid rgba(76,72,68,0.72)",
        boxShadow: "0 8px 18px rgba(0,0,0,0.75)",
        minWidth: 160,
      }}
    >
      {showIcon && (
        <div
          className="mt-[1px] ml-[1px] shrink-0 w-[48px] h-[48px]"
          style={{ background: iconUrl || undefined }}
        >
          {!iconUrl && (
            <img className="w-full h-full object-cover" src="/logo.png" />
          )}
        </div>
      )}
      <div className="flex-1 min-w-0">
        {/* Item name header */}
        <div
          className={`flex items-center px-2 py-[5px] border-b border-[#4a4540]/50 text-[12px] font-semibold leading-tight ${itemInfo?.nameColor}`}
        >
          {item?.name}
        </div>

        {/* Type / base stats */}
        <div className="px-2 py-1.5 border-b border-neutral-800/70 flex flex-col gap-[2px]">
          {itemInfo?.typeName && (
            <div className="text-neutral-400">{itemInfo.typeName}</div>
          )}
          <div className="flex items-center gap-3 text-neutral-400">
            <span>
              Level <span className="text-btgold">{item.level}</span>
            </span>
            {(itemInfo?.isArmor || itemInfo?.isWeapon) && item.quality > 0 && (
              <span>
                Quality <span className="text-btgold">{item.quality}%</span>
              </span>
            )}
          </div>
          {itemInfo?.isArmor && (
            <div className="flex items-center gap-3 text-neutral-400">
              <span>
                AF <span className="text-btgold">{item.dps_af}</span>
              </span>
              <span>
                Abs <span className="text-btgold">{item.spd_abs}%</span>
              </span>
            </div>
          )}
          {itemInfo?.isWeapon && item.dps_af > 0 && (
            <div className="flex items-center gap-3 text-neutral-400">
              <span>
                DPS{" "}
                <span className="text-btgold">
                  {(item.dps_af / 10).toFixed(1)}
                </span>
              </span>
              <span>
                Spd{" "}
                <span className="text-btgold">
                  {(item.spd_abs / 10).toFixed(1)}
                </span>
              </span>
              {itemInfo.damageType && (
                <span className="text-neutral-400">{itemInfo.damageType}</span>
              )}
            </div>
          )}
          {item.object_type === eObjectType.Shield && (
            <div className="text-neutral-400">
              {getShieldName(
                (item as any).Type_Damage ||
                  item?.type_damage ||
                  item?.damage_type ||
                  0,
              )}
            </div>
          )}
          {!itemInfo?.isArmor && !itemInfo?.isWeapon && item.count > 1 && (
            <div className="text-neutral-400">
              Count <span className="text-btgold">{item.count}</span>
            </div>
          )}
        </div>

        {/* Bonus lines */}
        {bonusLines.length > 0 && (
          <div className="px-2 py-1.5 flex flex-col gap-[2px]">
            {bonusLines.map((line, i) => (
              <div key={i} className="text-neutral-200 leading-snug">
                {line}
              </div>
            ))}
          </div>
        )}

        {/* Utility */}
        {item.utility != null && item.utility > 0 && (
          <div className="border-t border-neutral-800/70 px-2 py-1 flex justify-between text-neutral-400">
            <span>Utility</span>
            <span className="text-btgold">{item.utility}</span>
          </div>
        )}
      </div>
    </div>
  );
}
