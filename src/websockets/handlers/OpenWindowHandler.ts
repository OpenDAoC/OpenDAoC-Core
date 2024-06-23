import { WebviewWindow } from "@tauri-apps/api/webviewWindow";

export const openWindow = (dto: Dto) => {
    console.log("dto", dto);

    let url = "/btui/auctionhouse";
    let width = 470;
    let height = 785;
    if (dto)
        switch (dto.WindowName) {
            case "Craft":
                url = "/btui/craft";
                break;
            case "Journal":
                url = "/btui/journal";
                break;
            case "Macros":
                url = "/btui/macros";
                break;
            case "MarketExplorer":
                url = "/btui/auctionhouse";
                width = 1000;
                break;
            case "Enhance":
                url = "/btui/enhance";
                width = 690;
                height = 756;
                break;
            case "Menu":
                url = "/btui/menu";
                width = 600;
                height = 80;
                break;
        }
    new WebviewWindow(url, {
        url: url,
        "title": "BTUI",
        alwaysOnTop: true,
        skipTaskbar: true,
        "hiddenTitle": true,
        transparent: true,
        decorations: false,
        resizable: false,
        width: width,
        height: height,
        visible: true,
        shadow: false,
        "center": true,


    })


}
class Dto {
    WindowName!: string;
}