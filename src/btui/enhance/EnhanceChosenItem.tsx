import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';

import { getCurrentWindow } from '@tauri-apps/api/window';

import icon_data from "../../data/icon_data.json";
import DAoCButton from '../components/DAoCButton';
import { Disclosure } from '@headlessui/react';
import { httpGet, httpPost } from '../../http/http';
import { eCraftingSkill, getItemImageUrl2, renderSpellIcon, WindowType } from '../../util';
import { CONFIG } from '../../config';
import Tooltip from 'rc-tooltip';
import EnhanceItemTooltip from '../components/EnhanceItemTooltip';
import EnhanceMaterialTooltip from '../components/EnhanceMaterialTooltip';
import BTUIWindow from '../components/BTUIWindow';
import ExperienceBar from '../components/ExperienceBar';
import { MessageType } from '../../websockets/MessageType';
import { InventoryItem } from '../auctionhouse';
import { PlayerInfo } from '../api/player';
import { ItemToEnhance } from '.';
 
interface Props {

  item: { player: string, item: ItemToEnhance } | undefined;
}
function EnhanceChosenItem({ item }: Props) { 
   
  const [isComplete, setIsComplete] = useState<boolean>(false);
  const [crafterName, setCrafterName] = useState<string>("");

  
 
  return (
    <div>Enhance item {item?.item.name}</div>
  )
}

export default EnhanceChosenItem;