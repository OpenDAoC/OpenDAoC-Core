import {
    getAllWebviewWindows,
    getCurrentWebviewWindow,
    WebviewWindow,
} from "@tauri-apps/api/webviewWindow";

import * as fs from "@tauri-apps/plugin-fs";
import { WindowType } from "../../util";
import { BaseDirectory } from "@tauri-apps/plugin-fs";

import { primaryMonitor } from "@tauri-apps/api/window";

class BTWindow {
    webViewWindow!: WebviewWindow;
    windowName!: string;
}
let openWindows: BTWindow[] = [];

// Set up main window close handler to close all child windows
//let isMainWindowCloseHandlerSet = false;
// const setupMainWindowCloseHandler = async () => {
//     if (isMainWindowCloseHandlerSet) return;

//     const mainWindow = getCurrentWebviewWindow();
//     await mainWindow.onCloseRequested(async () => {
//         console.log("[WindowHandler] Main window close requested, closing all child windows");
//         // Close all open child windows
//         for (const window of openWindows) {
//             try {
//                 await window.webViewWindow.close();
//             } catch (error) {
//                 console.error(`Failed to close window ${window.windowName}:`, error);
//             }
//         }
//         openWindows = [];
//     });

//     isMainWindowCloseHandlerSet = true;
// };

export const openWindow = async (dto: Dto, extraData?: any) => {
    console.debug("[WindowHandler] openWindows trying to open " + dto.WindowName, openWindows);

    let windows = await getAllWebviewWindows();
    console.debug(`[WindowHandler] we have ${windows.length} windows available`);
    try {
        for (let i = 0; i < windows.length; i++) {
            let win = windows[i];
            console.debug(`[WindowHandler] label of window: ${win.label}`);
            if (dto.WindowName.toLowerCase() == win.label) {
                console.debug("[WindowHandler] WINDOW above is already open lets focus it");
                await win.show();
                await win.setAlwaysOnTop(true);
                await win.setFocus();
                await win.setIgnoreCursorEvents(false);
                console.debug(`[WindowHandler] ${win.label} should now be shown returning`);
                return;
            } else {
                console.debug(
                    "[WindowHandler] WINDOW above is not the one needed lets close(Hide) it",
                );
                await win.hide();
                await win.setAlwaysOnTop(false);
                await win.setIgnoreCursorEvents(true);
                console.debug(`[WindowHandler] Window should be hidden`);
            }
        }
    } catch (e) {
        console.log(`[WindowHandler] got error checking if window is open: ${e}`);
    }

    // Ensure main window close handler is set up
    // await setupMainWindowCloseHandler();
    let url = "/btui/auctionhouse";
    let width = 470;
    let height = 785;
    let type: WindowType = WindowType.Intro;
    if (dto) {
        console.debug(`[WindowHandler] setting ui to ${dto.WindowName}`);
        switch (dto.WindowName) {
            case "Craft":
                url = "/btui/craft";
                width = 650;
                type = WindowType.Craft;
                break;
            case "Bug":
                url = "/btui/bugs";
                width = 650;
                type = WindowType.Craft;
                break;
            case "Delve":
                url = "/btui/delve";
                type = WindowType.Delve;
                width = 1000;
                height = 657;
                localStorage.setItem("WindowExtraData", JSON.stringify(extraData));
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
            case "Launcher":
                url = "/";
                type = WindowType.Intro;
                width = 1000;
                height = 657;
                break;
            case "None":
                for (let i = 0; i < windows.length; i++) {
                    let win = windows[i];
                    await win.hide();
                    await win.setAlwaysOnTop(false);
                    await win.setIgnoreCursorEvents(true);
                    return;
                }
        }
    }

    // let typeAlreadyOpen: BTWindow | undefined = undefined;

    // for (let window of openWindows) {
    //     console.log(
    //         `window.. ${window.windowName} v ${dto.WindowName}`,
    //         window.windowName === dto.WindowName,
    //     );
    //     if (window.windowName === dto.WindowName) {
    //         typeAlreadyOpen = window;
    //         break;
    //     }
    // }
    // if (typeAlreadyOpen) {
    //     console.log("[WindowHandler] Already open", typeAlreadyOpen.windowName);
    //     typeAlreadyOpen.webViewWindow.emit("force_show", { url: url, windowName: dto.WindowName });
    //     return;
    // }
    // //typeAlreadyOpen stuff isnt working right now: 17:30 firday
    // console.log("[WindowHandler] typeAlreadyOpen", typeAlreadyOpen);
    // console.log("[WindowHandler] dto", dto);
    console.debug(`[WindowHandler] New windoes url is  ${url}`);
    try {
        let pos = {
            x: 100,
            y: 100,
            windowScale: 1,
        };
        try {
            const data = await fs.readTextFile(`data/window_${WindowType[type]}`, {
                baseDir: BaseDirectory.Resource,
            });
            pos = JSON.parse(data);
        } catch (err) {}
        console.log(`[WindowHandler] Read file :)`, pos);
        const windowScale = pos.windowScale;
        const lastWindowScale = 1;
        let textScale = window.devicePixelRatio / lastWindowScale;
        const scaleFactor = await (await getCurrentWebviewWindow()).scaleFactor();
        textScale = textScale / scaleFactor;
        console.log("[WindowHandler] textScale", textScale);
        var offsetWidth = 0 + width * textScale;
        var offsetHeight = 0 + height * textScale;
        offsetWidth *= windowScale;
        offsetHeight *= windowScale;
        const monitor = await primaryMonitor();
        if (
            monitor &&
            (pos.x * scaleFactor > monitor?.size.width ||
                pos.y * scaleFactor > monitor?.size.height)
        ) {
            pos.x = 100;
            pos.y = 100;
        }

        console.log(
            `[WindowHandler] Create window ${url} with width ${offsetWidth} and height ${offsetHeight}`,
        );
        const d = new WebviewWindow(dto.WindowName.toLowerCase(), {
            url: `${url}?windowScale=${windowScale}`,
            title: `BTUI - ${dto.WindowName}`,
            alwaysOnTop: true,
            skipTaskbar: true,
            hiddenTitle: true,
            transparent: true,
            decorations: false,
            resizable: false,
            width: offsetWidth,
            height: offsetHeight,
            visible: true,
            shadow: false,
            x: pos.x,
            y: pos.y,
        });
        d.once("tauri://webview-created", async (event) => {
            console.debug(`got webview created ${event.event}`);
            await d.show();
            await d.setAlwaysOnTop(true);
            await d.setFocus();
            await d.setIgnoreCursorEvents(true);
        });

        //     openWindows.push({
        //         webViewWindow: d,
        //         windowName: dto.WindowName,
        //     });
        //     d.onCloseRequested(() => {
        //         console.log("[WindowHandler] close requested", dto.WindowName);
        //         //  openWindows.splice(openWindows.indexOf(d), 1);
        //         openWindows = openWindows.filter((a) => a.windowName !== dto.WindowName);
        //     });
        //     localStorage.setItem("Dooodi", "josh");
        //     d.emit("statetest", {
        //         name: "joshhhh",
        //     });

        //     console.log("[WindowHandler]  window.devicePixelRatio ", window.devicePixelRatio);
        //     //  dd.setZoom(0.2);
        //     // dd.setSize(new LogicalSize(500, 500));
    } catch (e) {
        console.error(`[WindowHandler] We got an error starting window: ${e}`);
    }
};
class Dto {
    WindowName!: string;
}
