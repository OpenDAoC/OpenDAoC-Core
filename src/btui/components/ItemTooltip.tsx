
import { useEffect, useState } from "react";
import {  eDamageType, eObjectType, getConLevel, getItemImageUrl2, getPropertyLineText } from "../../util";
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
        nameColor: "daoc-gray"
    });


    useEffect(() => {
        if (!item) return;
        let uu = getItemImageUrl2(item?.model, 2);
        setIconUrl(uu);

        let con = getConLevel(item.level, playerLevel)
        console.log("concon", con);
        let newItemInfo: ItemInfo = {
            "typeName": "default",
            isArmor: false,
        };
        if (con >= 3) {
            newItemInfo.nameColor = "daoc-purple";
        }
        else if (con === 2) {
            newItemInfo.nameColor = "daoc-red";
        }
        else if (con === 1) {
            newItemInfo.nameColor = "daoc-orange";
        }
        else if (con === 0) {
            newItemInfo.nameColor = "daoc-yellow";
        }
        else if (con === -1) {
            newItemInfo.nameColor = "daoc-blue";
        } else if (con === -2) {
            newItemInfo.nameColor = "daoc-green";
        } else {
            newItemInfo.nameColor = "daoc-gray";
        }
        if (item) {

            if (item.object_type >= eObjectType.GenericArmor && item.object_type <= eObjectType.Scale) {
                newItemInfo.typeName = eObjectType[item.object_type] + " Armor";
                newItemInfo.isArmor = true;
            } else if (item.object_type >= eObjectType.GenericWeapon && item.object_type <= eObjectType.MaulerStaff) {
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
                
                newItemInfo.typeName = ``;//Level ${item.level}`;
            }
            if (item.isTrash) {
                newItemInfo.typeName = "Salvage Loot";
            }
        }

        setItemInfo(newItemInfo)
    }, [item]);

    if (!item) {
        return (<></>)
    }
    return (
        <div className="flex justify-start items-start easyFont pointer-events-none">
            {showIcon && (
                <div className='mr-1'>
                    {iconUrl && (
                        <div className={`- w-[64px] h-[64px] rounded-md mb-1`} style={{ background: iconUrl }}>
                        </div>

                    )}
                    {!iconUrl && (
                        <img className="-m-2 w-12 h-12 rounded-md mb-2" src="/logo.png" />
                    )}
                </div>
            )}
            <div className="bg-black border border-yellow-800 border-opacity-20 rounded-md text-white p-1 text-xss">
                <div className={`${itemInfo?.nameColor} text-xss leading-none mb-px`}>{item?.name}</div>

                <div className="px-0">


                    <div className="flex flex-col justify-between w-full items-start leading-none">

                        <div className="">{itemInfo?.typeName}</div>
                        {(!itemInfo?.isArmor && !itemInfo?.isWeapon && item.count > 1) && (<div className="">{item.count} count</div>)}
                        {itemInfo?.isArmor && (<div className="">Factor: {item?.dps_af}</div>)}
                        {itemInfo?.isArmor && (<div className="">Absorb: {item?.spd_abs}%</div>)}
                        {itemInfo?.damageType && (<div className="">{itemInfo?.damageType} Damage</div>)}
                        {itemInfo?.isWeapon && item?.dps_af > 0 && (
                            <div className="flex justify-start items-center gap-2">
                                <div>Dps: {(item?.dps_af / 10)}</div>
                                <div>Spd: {(item?.spd_abs / 10)}</div>
                            </div>
                        )}
                        <div className="">Level {item?.level}</div>
                    </div>
                    {Array(10).fill(1).map((_: number,i: number) => {
                        /* if (!item[`bonus${[el - 1]}`]) {
                             return null;
                         }*/
                        /*if (!item[`Bonus${i}Type`] || !item[`Bonus${i}Type`] || item[`Bonus${i}Type`] === 0) {
                            return null;
                        }*/
                        return (
                            <div key={i} className="text-xss     leading-none">{getPropertyLineText(i, item)}</div>
                        )
                    })}

                </div>

            </div>
        </div>
    )

}
