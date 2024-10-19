import { WebviewWindow } from "@tauri-apps/api/webviewWindow";
import * as fs from "@tauri-apps/plugin-fs";
import { WindowType } from "../../util";
import { BaseDirectory } from "@tauri-apps/plugin-fs";
import { getCurrentWindow } from '@tauri-apps/api/window';
import { primaryMonitor } from '@tauri-apps/api/window';

export const openWindow = async (dto: Dto) => {
    console.log("dto", dto);

    let url = "/btui/auctionhouse";
    let width = 470;
    let height = 785;
    let type: WindowType = WindowType.Intro;
    if (dto)
        switch (dto.WindowName) {
            case "Craft":
                url = "/btui/craft";
                width= 500;
                type = WindowType.Craft;
                break;
            case "Journal":
                url = "/btui/journal";
                type = WindowType.Journal;
                width = 1000;
                height = 657;
                break;
            case "Basic":
                url = "/btui/basic";
                break;
            case "Macros":
                url = "/btui/macros";
                type = WindowType.Macros;
                break;
            case "MarketExplorer":
                url = "/btui/auctionhouse";
                type = WindowType.AuctionHouse;
                width = 1000;
                break;
            case "Enhance":
                url = "/btui/enhance";
                type = WindowType.Enhance;
                width = 690;
                height = 756;
                break;
            case "Menu":
                url = "/btui/menu";
                type = WindowType.Menu;
                width = 600;
                height = 80;
                break;
            case "RealmHonor":
                url = "/btui/realmhonormenu";
                type = WindowType.RealmHonor;
                width = 1000;
                height = 657;
                break;
        }
    try {
        let pos = {
            x: 100,
            y: 100,
            windowScale: 1
        }
        try {
            const data = await fs.readTextFile(`data/window_${WindowType[type]}`, { baseDir: BaseDirectory.Resource });
            pos = JSON.parse(data);
        }
        catch (err) {

        }
        console.log(`Read file :)`, pos);
        const windowScale = pos.windowScale;
        const lastWindowScale = 1;
        let textScale = window.devicePixelRatio / lastWindowScale;
        const scaleFactor = await (await getCurrentWindow()).scaleFactor();
        textScale = textScale / scaleFactor;
        var offsetWidth = 0 + (width * textScale);
        var offsetHeight = 0 + height * textScale;
        offsetWidth *= windowScale;
        offsetHeight *= windowScale;
        const monitor = await primaryMonitor();
        if (monitor && ((pos.x * scaleFactor) > monitor?.size.width || (pos.y * scaleFactor) > monitor?.size.height)) {
            pos.x = 100;
            pos.y = 100;
        }


        const d = new WebviewWindow(url, {
            url: `${url}?windowScale=${windowScale}`,
            "title": "BTUI",
            alwaysOnTop: true,
            skipTaskbar: true,
            "hiddenTitle": true,
            transparent: true,
            decorations: false,
            resizable: false,
            width: offsetWidth,
            height: offsetHeight,
            visible: true,
            shadow: false,
            x: pos.x,
            y: pos.y,



        }) 
        localStorage.setItem("Dooodi", "josh");
        d.emit("statetest", {
            name: "joshhhh"
        })
 
        console.log(" window.devicePixelRatio ", window.devicePixelRatio);
        //  dd.setZoom(0.2);
        // dd.setSize(new LogicalSize(500, 500));


    }
    catch (e) {

    }



}
class Dto {
    WindowName!: string;
}