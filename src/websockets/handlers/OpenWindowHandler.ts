import { WebviewWindow } from "@tauri-apps/api/webviewWindow";
import * as fs from "@tauri-apps/plugin-fs";
import { WindowType } from "../../util";
import { BaseDirectory } from "@tauri-apps/plugin-fs";
import { getCurrentWindow } from '@tauri-apps/api/window';
import { primaryMonitor } from '@tauri-apps/api/window';

class BTWindow {
    webViewWindow!: WebviewWindow;
    windowName!: string;

}
let openWindows: BTWindow[] = [];

// Set up main window close handler to close all child windows
let isMainWindowCloseHandlerSet = false;
const setupMainWindowCloseHandler = async () => {
    if (isMainWindowCloseHandlerSet) return;

    const mainWindow = getCurrentWindow();
    await mainWindow.onCloseRequested(async () => {
        console.log("Main window close requested, closing all child windows");
        // Close all open child windows
        for (const window of openWindows) {
            try {
                await window.webViewWindow.close();
            } catch (error) {
                console.error(`Failed to close window ${window.windowName}:`, error);
            }
        }
        openWindows = [];
    });

    isMainWindowCloseHandlerSet = true;
};
export const openWindow = async (dto: Dto, extraData: any = {}) => {
    console.log("openWindows trying to open " + dto.WindowName, openWindows);

    localStorage.setItem("WindowExtraData", JSON.stringify(extraData));

    // Ensure main window close handler is set up
    await setupMainWindowCloseHandler();
    let url = "/btui/auctionhouse";
    let width = 470;
    let height = 785;
    let type: WindowType = WindowType.Intro;
    if (dto) {
        switch (dto.WindowName) {
            case "Craft":
            case "Enhance":
                url = "/btui/craft";
                width = 650;
                type = WindowType.Craft;
                if (dto.WindowName === "Enhance") {
                    localStorage.setItem("Tab", JSON.stringify({
                        tab: "Enhance"
                    }));
                }
                break;
            case "Bug":
                url = "/btui/bugs";
                width = 650;
                type = WindowType.Craft;
                break;
            case "Journal":
                url = "/btui/journal";
                type = WindowType.Journal;
                width = 1000;
                height = 657;
                break;
            case "Map":
                url = "/btui/map";
                type = WindowType.Map;
                width = 1000;
                height = 657;
                break;
            case "RealmWarMap":
                url = "/btui/map";
                type = WindowType.Map;
                width = 1000;
                height = 657;
                
                localStorage.setItem("Map", JSON.stringify({
                    map: "Frontiers"
                }));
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
    }

    let typeAlreadyOpen: BTWindow | undefined = undefined;

    for (let window of openWindows) {
        console.log(`window.. ${window.windowName} v ${dto.WindowName}`, window.windowName === dto.WindowName);
        if (window.windowName === dto.WindowName) {
            typeAlreadyOpen = window;
            break;
        }
    }
    if (typeAlreadyOpen) {
        console.log("Already open", typeAlreadyOpen.windowName);
        typeAlreadyOpen.webViewWindow.emit("force_show", { url: url, windowName: dto.WindowName });
        return;
    }
    //typeAlreadyOpen stuff isnt working right now: 17:30 firday
    console.log("typeAlreadyOpen", typeAlreadyOpen);
    console.log("dto", dto);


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
        console.log("textScale", textScale);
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
            "title": `BTUI - ${dto.WindowName}`,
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
        openWindows.push({
            webViewWindow: d,
            windowName: dto.WindowName
        });
        d.onCloseRequested(() => {
            console.log("close requested", dto.WindowName);
            //  openWindows.splice(openWindows.indexOf(d), 1);
            openWindows = openWindows.filter(a => a.windowName !== dto.WindowName);
        });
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