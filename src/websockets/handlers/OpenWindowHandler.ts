import { WebviewWindow } from "@tauri-apps/api/window";

export const openWindow = (dto: Dto) => {
    console.log("dto", dto);

    let url = "/btui/auctionhouse";
    switch (dto.WindowName) {
        case "Craft":
            url = "/btui/craft";
            break;
        case "Macros":
            url = "/btui/macros";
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
        width: 470,
        height: 785,
        visible: true,
    })


}
class Dto {
    WindowName!: string;
}