import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';

import { getCurrent } from '@tauri-apps/api/window';

import icon_data from "../../data/icon_data.json";
import DAoCButton from '../components/DAoCButton';
import { Disclosure } from '@headlessui/react';
import { httpGet, httpPost } from '../../http/http';
import { getItemImageUrl2, renderSpellIcon } from '../../util';
import { CONFIG } from '../../config';
import Tooltip from 'rc-tooltip';
import EnhanceItemTooltip from '../components/EnhanceItemTooltip';
import EnhanceMaterialTooltip from '../components/EnhanceMaterialTooltip';
import BTUIWindow from '../components/BTUIWindow';

function Introduction() {
  return (
    <BTUIWindow>
      <div id="mainBTUI" className='relative bg_91p w-[687px] h-[756px] pl-[20px] pr-[44px] pt-14 rounded-lg select-none'>

        <div data-tauri-drag-region className=' h-[42px] cursor-move leading-[40px] absolute top-[0px] font-bold text-white text-lg left-0 w-full text-center'>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <div data-tauri-drag-region>Enhance Item</div>
          <button onClick={() => { getCurrent().close() }} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>
        </div>

      </div >
    </BTUIWindow>
  )
}
export default Introduction

