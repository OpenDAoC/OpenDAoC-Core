import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';

import './radial.css'
import BTUIWindow from '../components/BTUIWindow';
import { Menu, MenuItem, SubMenu } from "@spaceymonk/react-radial-menu";
import { useClientStore } from '../../store/clientStore';
import { getCurrent } from "@tauri-apps/api/window";
import { isInExecutable } from '../../http/http';

function BTMenu() {

  const [show, setShow] = useState(true);
  const [position, setPosition] = useState({ x: 1720, y: 520 });

  // You can also use separate handler for each item
  const handleItemClick = (event: any, index: number, data: any) => {
    console.log(`[MenuItem] ${data} clicked`);
    setShow(false); // you should handle your menu visibility yourself
  };
  const handleSubMenuClick = (event: any, index: number, data: any) => {
    console.log(`[SubMenu] ${data} clicked`);
  };
  const handleDisplayClick = (event: any, index: number, data: any) => {
    console.log(`[Display] ${position} clicked`);
  };

  const isWindowActive = useClientStore((state) => state.isWindowActive);
  useEffect(() => {
    try {
      if (isInExecutable()) {
        if (!isWindowActive) {
          //getCurrent().minimize()
          //getCurrent().setIgnoreCursorEvents(true);
        } else {
          //getCurrent().setIgnoreCursorEvents(false);
        }
      }
    }
    catch (e) {

    }
  }, [isWindowActive]);
  return (
    <BTUIWindow width={687}>
      <div id="mainBTUI" className='text-red-500 pointer-events-none relative w-[3440px] h-[1440p] select-none'>
        <div
          // right click event
          onContextMenu={(e) => {
            //e.preventDefault();
            /*
            setShow(true);
            // if your div is not full screen, you should remove the offset
            // via getBoundingClientRect().left and getBoundingClientRect().top
            // check `src/stories/BasicControls.stories.tsx` for an example
            setPosition({ x: e.clientX, y: e.clientY });*/
          }}
    
          className='radial relative pointer-events-auto'
        >
          <img onClick={() => setShow(!show)} src="/icon.png" className="menuButton fixed left-[1690px] top-[490px] w-16 h-16 cursor-pointer"/>
          <Menu
            centerX={position.x}
            centerY={position.y}
            innerRadius={70}
            outerRadius={180}
            show={show}
            animation={["fade", "scale"]}
            animationTimeout={150}
            drawBackground
            
          >
            <SubMenu
              onDisplayClick={handleDisplayClick}
              onItemClick={handleSubMenuClick}
              itemView="My Character"
              data="2. Sub Menu"
              displayPosition="bottom"
            >

              <MenuItem onItemClick={handleItemClick} data="1. Item">
                <div className='text-white'>Tome</div>
              </MenuItem>
              <MenuItem onItemClick={handleItemClick} data="2.1. Item">
                <div className='text-white'>Train</div>
              </MenuItem>
              <MenuItem onItemClick={handleItemClick} data="2.2. Item">
                <div className='text-white'>Class Builder</div>
              </MenuItem>

            </SubMenu>

            <SubMenu
              onDisplayClick={handleDisplayClick}
              onItemClick={handleSubMenuClick}
              itemView="Social"
              data="2. Sub Menu"
              displayPosition="bottom"
            >
              <MenuItem onItemClick={handleItemClick} data="2.1. Item">
                <div className='text-white'>Friends</div>
              </MenuItem>
              <MenuItem onItemClick={handleItemClick} data="2.2. Item">
                <div className='text-white'>Guild</div>
              </MenuItem>
            </SubMenu>

            <SubMenu
              onDisplayClick={handleDisplayClick}
              onItemClick={handleSubMenuClick}
              itemView="Craft"
              data="Craft"
              displayPosition="bottom"
              className="text-red-500"
            
            >
              <MenuItem onItemClick={handleItemClick} data="2.1. Item">
                <div className='text-white'>Craft Items</div>
              </MenuItem>
              <MenuItem onItemClick={handleItemClick} data="2.2. Item">
                <div className='text-white'>Enhance</div>
              </MenuItem>
              <MenuItem onItemClick={handleItemClick} data="2.2. Item">
                <div className='text-white'>Salvage</div>
              </MenuItem>
            </SubMenu>
          </Menu>
        </div>
      </div >
    </BTUIWindow>
  )
}
export default BTMenu

