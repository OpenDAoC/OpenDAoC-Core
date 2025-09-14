import { WebviewWindow, getAllWebviewWindows } from "@tauri-apps/api/webviewWindow";
import * as fs from "@tauri-apps/plugin-fs";
import { WindowType } from "../../util";
import { BaseDirectory } from "@tauri-apps/plugin-fs";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { primaryMonitor } from "@tauri-apps/api/window";
import { invoke } from "@tauri-apps/api/core";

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
    console.debug(
        "[WindowHandler] openWindows trying to open " + dto.WindowName,
        openWindows,
        extraData,
    );

    let windows = await getAllWebviewWindows();
    console.debug(`[WindowHandler] we have ${windows.length} windows available`);
    try {
        // Ensure main window close handler is set up
        //await setupMainWindowCloseHandler();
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
                        localStorage.setItem(
                            "Tab",
                            JSON.stringify({
                                tab: "Enhance",
                            }),
                        );
                    } else if (dto.WindowName === "Craft") {
                        localStorage.setItem(
                            "Tab",
                            JSON.stringify({
                                tab: "Craft",
                            }),
                        );
                    }
                    dto.WindowName = "Craft";
                    break;
                case "Bug":
                    url = "/btui/bugs";
                    width = 650;
                    type = WindowType.Craft;
                    break;
                // case "Journal":
                //     url = "/btui/journal";
                //     type = WindowType.Journal;
                //     width = 1000;
                //     height = 657;
                //     dto.WindowName = "Map";
                //     break;
                case "Journal":
                case "Map":
                    url = "/btui/map";
                    type = WindowType.Map;
                    width = 1000;
                    height = 657;
                    dto.WindowName = "Map";
                    break;
                case "RealmWarMap":
                    url = "/btui/map";
                    type = WindowType.Map;
                    width = 1000;
                    height = 657;
                    dto.WindowName = "Map";
                    localStorage.setItem(
                        "Map",
                        JSON.stringify({
                            map: "Frontiers",
                        }),
                    );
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
                case "None":
                    return;
            }
        }
        try {
            for (let i = 0; i < windows.length; i++) {
                let win = windows[i];
                if (win.label == dto.WindowName.toLowerCase()) {
                    win.emit("force_show", { url: url, windowName: dto.WindowName });
                    invoke("set_game_focused");
                    return;
                }
                // console.debug(`[WindowHandler] label of window: ${win.label}`);
                // if (dto.WindowName == "Enhance") {
                //     localStorage.setItem(
                //         "Tab",
                //         JSON.stringify({
                //             tab: "Enhance",
                //         }),
                //     );
                //     if (win.label == "craft") {
                //         await win.show();
                //         await win.setAlwaysOnTop(true);
                //         await win.setFocus();
                //         await win.setIgnoreCursorEvents(false);
                //         console.debug(`[WindowHandler] ${win.label} should now be shown returning`);
                //         return;
                //     }
                // } else if (dto.WindowName == "Journal") {
                //     if (win.label == "map") {
                //         await win.show();
                //         await win.setAlwaysOnTop(true);
                //         await win.setFocus();
                //         await win.setIgnoreCursorEvents(false);
                //         console.debug(`[WindowHandler] ${win.label} should now be shown returning`);
                //         return;
                //     }
                // } else if (dto.WindowName === "None") {
                //     await win.hide();
                //     await win.setAlwaysOnTop(false);
                //     await win.setIgnoreCursorEvents(true);
                //     console.debug(`[WindowHandler] ${dto.WindowName} == None hiding ${win.label}`);
                // } else if (dto.WindowName.toLowerCase() == win.label) {
                //     console.debug("[WindowHandler] WINDOW above is already open lets focus it");
                //     if (dto.WindowName == "Craft") {
                //         localStorage.setItem(
                //             "Tab",
                //             JSON.stringify({
                //                 tab: "Craft",
                //             }),
                //         );
                //     }
                //     await win.show();
                //     await win.setAlwaysOnTop(true);
                //     await win.setFocus();
                //     await win.setIgnoreCursorEvents(false);
                //     console.debug(`[WindowHandler] ${win.label} should now be shown returning`);
                //     return;
                // } else {
                //     console.debug(
                //         `[WindowHandler] ${win.label} WINDOW above is not the one needed lets close(Hide) it`,
                //     );
                //     await win.hide();
                //     await win.setAlwaysOnTop(false);
                //     await win.setIgnoreCursorEvents(true);
                //     console.debug(`[WindowHandler] ${win.label} Window should be hidden`);
                // }
                // if (dto.WindowName == "None") {
                //     return;
                // }
            }
        } catch (e) {
            console.error(`[WindowHandler] got error checking if window is open: ${e}`);
        }

        //let typeAlreadyOpen: BTWindow | undefined = undefined;

        // for (let window of openWindows) {
        //     console.debug(
        //         `window.. ${window.windowName} v ${dto.WindowName}`,
        //         window.windowName === dto.WindowName,
        //     );
        //     if (window.windowName === dto.WindowName) {
        //         typeAlreadyOpen = window;
        //         break;
        //     }
        // }
        // if (typeAlreadyOpen) {
        //     console.debug("Already open", typeAlreadyOpen.windowName);
        //     typeAlreadyOpen.webViewWindow.emit("force_show", { url: url, windowName: dto.WindowName });
        //     return;
        // }
        // //typeAlreadyOpen stuff isnt working right now: 17:30 firday
        // console.debug("typeAlreadyOpen", typeAlreadyOpen);
        // console.debug("dto", dto);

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
        console.log(`Read file :)`, pos);
        const windowScale = pos.windowScale;
        const lastWindowScale = 1;
        let textScale = window.devicePixelRatio / lastWindowScale;
        const scaleFactor = await (await getCurrentWindow()).scaleFactor();
        textScale = textScale / scaleFactor;
        console.log("textScale", textScale);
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
        // d.once("tauri://webview-created", async (event) => {
        //     console.debug(`got webview created ${JSON.stringify(event.payload)}`);
        //     await d.show();
        //     //await d.setAlwaysOnTop(true);
        //     // await d.setFocus();
        //     await d.hide();
        //     //await d.setIgnoreCursorEvents(false);
        // });

        // openWindows.push({
        //     webViewWindow: d,
        //     windowName: dto.WindowName,
        // });
        d.onCloseRequested(() => {
            console.log("close requested", dto.WindowName);
            //  openWindows.splice(openWindows.indexOf(d), 1);
            //openWindows = openWindows.filter((a) => a.windowName !== dto.WindowName);
        });
        localStorage.setItem("Dooodi", "josh");
        d.emit("statetest", {
            name: "joshhhh",
        });

        console.log(" window.devicePixelRatio ", window.devicePixelRatio);
        invoke("set_game_focused");
        //  dd.setZoom(0.2);
        // dd.setSize(new LogicalSize(500, 500));
    } catch (e) {
        console.error(`[WindowHandler] got error opening ${dto.WindowName}: ${e}`);
    }
};

class Dto {
    WindowName!: string;
}
