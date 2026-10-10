import {
  eDamageType,
  eObjectType,
  getItemHandLabel,
  getItemConLevel,
  getItemImageUrl2,
  getPropertyLineText,
} from "../../util";
import { InventoryItem } from "../auctionhouse";

const isArmorItem = (item: InventoryItem) =>
  item.object_type >= eObjectType.GenericArmor &&
  item.object_type <= eObjectType.Scale;

const isWeaponItem = (item: InventoryItem) =>
  item.object_type >= eObjectType.GenericWeapon &&
  item.object_type <= eObjectType.MaulerStaff;

// Utility from the bonus fields, for items where it is not pre-calculated.
export function computeUtility(item: InventoryItem) {
  if (item.utility != null && item.utility > 0) return item.utility;
  let u = 0;
  for (let i = 1; i <= 10; i++) {
    const bType = (item as any)[`bonus${i}Type`] as number | undefined;
    const bVal = (item as any)[`bonus${i}`] as number | undefined;
    if (!bType || !bVal) continue;
    if (bType >= 1 && bType <= 8)
      u += (bVal * 2) / 3; // Stats
    else if (bType === 9)
      u += bVal * 2; // Power Pool
    else if (bType === 10)
      u += bVal * 0.25; // Hits
    else if (bType >= 11 && bType <= 19)
      u += bVal * 2; // Resists
    else if (bType >= 20 && bType <= 115)
      u += bVal * 5; // Skills
    else if (
      bType === 163 ||
      bType === 164 ||
      bType === 167 ||
      bType === 168 ||
      bType === 213
    )
      u += bVal * 10; // All-X skills
  }
  return u;
}

// The stats an item's tooltip actually puts on screen. Only these take part in
// a comparison, so a value is never tinted against a number the other tooltip
// does not show.
function visibleStats(item: InventoryItem) {
  const isArmor = isArmorItem(item);
  const isWeapon = isWeaponItem(item);
  const utility = computeUtility(item);
  return {
    level: item.level,
    quality: (isArmor || isWeapon) && item.quality > 0 ? item.quality : null,
    abs: isArmor ? item.spd_abs : null,
    utility: utility > 0 ? utility : null,
  };
}

interface Props {
  item?: InventoryItem;
  showIcon?: boolean;
  // Adds a "Unique item" line for random generated drops.
  showUnique?: boolean;
  hideActions?: boolean;
  playerLevel: number;
  fallbackName?: string;
  // The other item in a two-item comparison. When set, each stat both tooltips
  // display is tinted green on the higher value and red on the lower one.
  compareAgainst?: InventoryItem;
}
export default function ItemTooltip({
  item,
  showIcon,
  showUnique,
  playerLevel,
  fallbackName,
  compareAgainst,
}: Props) {
  const iconUrl = item ? getItemImageUrl2(item.model, 1) : "";

  const itemInfo = (() => {
    if (!item)
      return {
        typeName: "",
        nameColor: "daoc-gray",
        isArmor: false,
        isWeapon: false,
        damageType: undefined as string | undefined,
      };
    const nameColor = getItemConLevel(item.level, playerLevel);
    let typeName = "";
    let isArmor = false;
    let isWeapon = false;
    let damageType: string | undefined;

    if (
      item.object_type >= eObjectType.GenericArmor &&
      item.object_type <= eObjectType.Scale
    ) {
      typeName = eObjectType[item.object_type] + " Armor";
      isArmor = true;
    } else if (
      item.object_type >= eObjectType.GenericWeapon &&
      item.object_type <= eObjectType.MaulerStaff
    ) {
      let type = eObjectType[item.object_type];
      type = type.replace("Weapon", " Weapon");
      type = type.replace("HandToHand", " Hand-to-Hand");
      if (!type.includes("Weapon")) type += " Weapon";
      typeName = type;
      isWeapon = true;
      if (item.damage_type) damageType = eDamageType[item.damage_type];
    }
    if (item.isTrash) typeName = "Salvage Loot";
    return { typeName, nameColor, isArmor, isWeapon, damageType };
  })();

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

  const displayUtility = computeUtility(item);

  const stats = visibleStats(item);
  const otherStats = compareAgainst ? visibleStats(compareAgainst) : null;

  const compareClass = (mine: number | null, theirs: number | null) => {
    if (mine == null || theirs == null || mine === theirs) {
      return "text-btgold";
    }
    return mine > theirs ? "text-green-400" : "text-red-300";
  };

  const levelClass = compareClass(stats.level, otherStats?.level ?? null);
  const qualityClass = compareClass(stats.quality, otherStats?.quality ?? null);
  const absClass = compareClass(stats.abs, otherStats?.abs ?? null);
  const utilityClass = compareClass(stats.utility, otherStats?.utility ?? null);

  return (
    <div
      className="pointer-events-none text-left text-[13px] text-neutral-100"
      style={{
        background: "rgba(10,10,10,0.97)",
        border: "1px solid rgba(76,72,68,0.72)",
        boxShadow: "0 8px 18px rgba(0,0,0,0.75)",
        minWidth: 192,
      }}
    >
      <div>
        {/* Item name header */}
        <div
          className={`flex items-center gap-1.5 px-2 py-[3px] border-b border-[#4a4540]/50 text-[14px] font-bold leading-tight ${item?.name ? itemInfo.nameColor : "text-white"}`}
        >
          {showIcon && (
            <div
              className="h-[32px] w-[32px] shrink-0"
              style={{ background: iconUrl || undefined }}
            >
              {!iconUrl && (
                <img className="w-full h-full object-cover" src="/logo.png" />
              )}
            </div>
          )}
          {item?.name || fallbackName}
        </div>

        {/* Type / base stats */}
        <div
          className="px-2 pt-1 pb-1 border-b border-neutral-800/70 flex flex-col"
          style={{ gap: "1px" }}
        >
          {itemInfo.typeName && (
            <div className="text-neutral-400 leading-tight">
              {itemInfo.typeName}
            </div>
          )}
          {showUnique && item.unique && (
            <div className="text-neutral-300 leading-tight">Unique item</div>
          )}
          <div className="flex items-center gap-3 text-neutral-400 leading-tight">
            <span>
              Level <span className={levelClass}>{item.level}</span>
            </span>
            {(itemInfo.isArmor || itemInfo.isWeapon) && item.quality > 0 && (
              <span>
                Quality <span className={qualityClass}>{item.quality}%</span>
              </span>
            )}
          </div>
          {itemInfo.isArmor && (
            <div className="flex items-center gap-3 text-neutral-400 leading-tight">
              <span>
                AF <span className="text-btgold">{item.dps_af}</span>
              </span>
              <span>
                Abs <span className={absClass}>{item.spd_abs}%</span>
              </span>
            </div>
          )}
          {itemInfo.isWeapon && item.dps_af > 0 && (
            <div className="flex flex-wrap items-center gap-x-3 gap-y-0 text-neutral-400 leading-tight">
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
              <span className="text-btgold">{getItemHandLabel(item.hand)}</span>
            </div>
          )}
          {item.object_type === eObjectType.Shield && (
            <div className="text-neutral-400 leading-tight">
              {getShieldName(
                (item as any).Type_Damage ||
                  item?.type_damage ||
                  item?.damage_type ||
                  0,
              )}
            </div>
          )}
          {!itemInfo.isArmor && !itemInfo.isWeapon && item.count > 1 && (
            <div className="text-neutral-400 leading-tight">
              Count <span className="text-btgold">{item.count}</span>
            </div>
          )}
        </div>

        {/* Bonus lines */}
        {bonusLines.length > 0 && (
          <div className="px-2 py-1 flex flex-col gap-0">
            {bonusLines.map((line, i) => (
              <div key={i} className="text-neutral-200 leading-snug">
                {line}
              </div>
            ))}
          </div>
        )}

        {/* Utility */}
        {displayUtility > 0 && (
          <div className="border-t border-neutral-800/70 px-2 py-1 flex justify-between text-neutral-400">
            <span>Utility</span>
            <span className={utilityClass}>{displayUtility.toFixed(1)}</span>
          </div>
        )}
      </div>
    </div>
  );
}
