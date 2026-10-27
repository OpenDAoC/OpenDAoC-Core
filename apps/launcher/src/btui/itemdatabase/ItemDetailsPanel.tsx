import { InventoryItem } from "../auctionhouse/types";
import {
  eDamageType,
  eObjectType,
  getItemHandLabel,
  getItemConLevel,
  getItemImageUrl2,
  getPropertyLineText,
} from "../../util";
import { httpPost } from "../../http/http";
import { BTTextButton } from "../design-system";
import { useIconVersion } from "../hooks/useIconVersion";

interface ItemDetailsPanelProps {
  item: InventoryItem;
  playerLevel: number;
  onClose: () => void;
}

export default function ItemDetailsPanel({
  item,
  playerLevel,
  onClose,
}: ItemDetailsPanelProps) {
  const { iconVersion } = useIconVersion();
  const isTomeLocked = Boolean(item.unlockMessage);
  const isArmor =
    item.object_type >= eObjectType.GenericArmor &&
    item.object_type <= eObjectType.Scale;
  const isWeapon =
    item.object_type >= eObjectType.GenericWeapon &&
    item.object_type <= eObjectType.MaulerStaff;
  const isShield = item.object_type === eObjectType.Shield;

  const getTypeName = () => {
    if (isArmor) return eObjectType[item.object_type] + " Armor";
    if (isWeapon) {
      let type = eObjectType[item.object_type];
      type = type.replace("Weapon", " Weapon");
      type = type.replace("HandToHand", " Hand-to-Hand");
      if (!type.includes("Weapon")) type += " Weapon";
      return type;
    }
    if (isShield)
      return getShieldName(
        (item as any).Type_Damage || item.type_damage || item.damage_type || 0,
      );
    return "Magical Item";
  };

  const getShieldName = (typeDamage: number) => {
    switch (typeDamage) {
      case 0:
        return "Unknown";
      case 1:
        return "Small Shield";
      case 2:
        return "Medium Shield";
      case 3:
        return "Large Shield";
      default:
        return "Shield";
    }
  };

  const nameColor = getItemConLevel(item.level, playerLevel);

  // Collect all bonuses
  const bonuses: string[] = [];
  for (let i = 1; i <= 10; i++) {
    const text = getPropertyLineText(i, item);
    if (text) bonuses.push(text);
  }

  return (
    <div className="w-[250px] h-[433px] border-l border-neutral-700 flex flex-col bg-black bg-opacity-30">
      {/* Header */}
      <div className="flex justify-between items-center px-3 py-2 border-b border-neutral-700">
        <span className="text-[#94EF7B] outlineText text-sm">Item Details</span>
        <button
          onClick={onClose}
          className="text-neutral-400 hover:text-white text-lg leading-none"
        >
          ×
        </button>
      </div>

      {/* Content */}
      <div className="flex-grow overflow-y-auto p-3">
        {/* Item Icon and Name */}
        <div className="flex items-start gap-3 mb-4">
          <div
            style={{
              background: getItemImageUrl2(item.model, 1.5, iconVersion),
            }}
            className="w-[48px] h-[48px] flex-shrink-0 border border-neutral-600 rounded"
          />
          <div className="flex-grow min-w-0">
            <div className={`${nameColor} text-sm ysabeauBold leading-tight`}>
              {item.name}
            </div>
            <div className="text-neutral-400 text-sm mt-1">{getTypeName()}</div>
            <div className="text-neutral-500 text-sm">Level {item.level}</div>
          </div>
        </div>

        {/* Stats Section */}
        <div className="mb-4">
          <div className="text-[#94EF7B] text-sm mb-2 border-b border-neutral-700 pb-1">
            Stats
          </div>
          <div className="text-sm space-y-1">
            {isArmor && (
              <>
                <div className="flex justify-between">
                  <span className="text-neutral-400">Armor Factor</span>
                  <span className="text-white">{item.dps_af}</span>
                </div>
                <div className="flex justify-between">
                  <span className="text-neutral-400">Absorb</span>
                  <span className="text-white">{item.spd_abs}%</span>
                </div>
              </>
            )}
            {isWeapon && item.dps_af > 0 && (
              <>
                <div className="flex justify-between">
                  <span className="text-neutral-400">DPS</span>
                  <span className="text-white">
                    {(item.dps_af / 10).toFixed(1)}
                  </span>
                </div>
                <div className="flex justify-between">
                  <span className="text-neutral-400">Speed</span>
                  <span className="text-white">
                    {(item.spd_abs / 10).toFixed(1)}
                  </span>
                </div>
                {item.damage_type !== undefined && (
                  <div className="flex justify-between">
                    <span className="text-neutral-400">Damage Type</span>
                    <span className="text-white">
                      {eDamageType[item.damage_type]}
                    </span>
                  </div>
                )}
                <div className="flex justify-between gap-2">
                  <span className="text-neutral-400">Hand</span>
                  <span className="text-white text-right">
                    {getItemHandLabel(item.hand)}
                  </span>
                </div>
              </>
            )}
            {isShield && (
              <div className="flex justify-between">
                <span className="text-neutral-400">Size</span>
                <span className="text-white">
                  {getShieldName(
                    (item as any).Type_Damage ||
                      item.type_damage ||
                      item.damage_type ||
                      0,
                  )}
                </span>
              </div>
            )}
            <div className="flex justify-between">
              <span className="text-neutral-400">Quality</span>
              <span className="text-white">{item.quality}%</span>
            </div>
          </div>
        </div>

        {/* Bonuses Section */}
        {bonuses.length > 0 && (
          <div className="mb-4">
            <div className=" text-[#94EF7B]  text-sm mb-2 border-b border-neutral-700 pb-1">
              Bonuses
            </div>
            <div className="text-sm text-white space-y-1 text-left">
              {bonuses.map((bonus, idx) => (
                <div key={idx} className=" ">
                  {bonus}
                </div>
              ))}
              {item.procType && (
                <div className="text-sm text-white">
                  Proc: {item.procType}
                  {item.procValue ? ` ${item.procValue}` : ""}
                </div>
              )}
              {item.chargeType && (
                <div className="text-sm text-white">
                  Charge: {item.chargeType}
                  {item.chargeValue ? ` ${item.chargeValue}` : ""}
                </div>
              )}
            </div>
          </div>
        )}

        <BTTextButton
          height={24}
          disabled={isTomeLocked}
          onClick={async () => {
            await httpPost(`delveItem`, {
              objectId: item.id_nb,
            });
          }}
        >
          Delve
        </BTTextButton>

        {!!item.questRewards?.length && (
          <div>
            <div className="text-neutral-300 text-sm mb-2 border-b border-neutral-700 pb-1">
              Quest Rewards ({item.questRewards.length})
            </div>
            <div className="text-sm space-y-2 max-h-[150px] overflow-y-auto">
              {item.questRewards.map((quest) => (
                <div
                  key={quest.questId}
                  className="bg-neutral-800 bg-opacity-50 rounded p-2 text-neutral-200"
                >
                  {quest.questName}
                </div>
              ))}
            </div>
          </div>
        )}
        {/* Dropped By Section */}
        {item.mobsThatDrop && item.mobsThatDrop.length > 0 && (
          <div>
            <div className="text-[#94EF7B] text-sm mb-2 border-b border-neutral-700 pb-1">
              Dropped By ({item.mobsThatDrop.length})
            </div>
            <div className="text-sm space-y-2 max-h-[150px] overflow-y-auto">
              {item.mobsThatDrop.map((mob, idx) => (
                <div
                  key={idx}
                  className="bg-neutral-800 bg-opacity-50 rounded p-2"
                >
                  <div className="text-yellow-400">{mob.name}</div>
                  <div className="text-neutral-400 text-[13px]">
                    {mob.zoneName}
                  </div>
                </div>
              ))}
            </div>
          </div>
        )}

        {/* No drop info */}
        {(!item.mobsThatDrop || item.mobsThatDrop.length === 0) &&
          !item.questRewards?.length && (
            <div>
              <div className="text-[#94EF7B] text-sm mb-2 border-b border-neutral-700 pb-1">
                Dropped By
              </div>
              <div className="text-neutral-500 text-sm italic">
                No drop information available
              </div>
            </div>
          )}
      </div>
    </div>
  );
}
