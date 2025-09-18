import { getBTToken } from "../main";
import { fetch as tauriFetch } from "@tauri-apps/plugin-http";

export const httpGet = async (url: string) => {

    const token = await getBTToken();
    if (isInExecutable()) {
        const response = await tauriFetch(url, {
            method: "GET",
            headers: { "BT": token }
        });
        return await response.json();
    } else {
        let response = await fetch(url, {
            method: "GET",
            headers: { "Content-type": "application/json; charset=UTF-8", "BT": token },
        });
        const data = await response.json();
        return data;
    }
}
export const httpPost = async (url: string, bodyData: any) => {
    const token = await getBTToken();
    if (isInExecutable()) {
        const response = await tauriFetch(url, {
            method: "POST",
            body: JSON.stringify(bodyData),
            headers: { "Content-type": "application/json; charset=UTF-8", "BT": token }
        });
        const data = await response.json();
        return data;
    } else {
        let response = await fetch(url, {
            method: "POST",
            body: JSON.stringify(bodyData),
            headers: { "Content-type": "application/json; charset=UTF-8", "BT": token },
        });
        const data = await response.json();
        return data;
    }
}
export const isInExecutable = () => {
    const win: any = window;
    try {
        return '__TAURI_INTERNALS__' in win;
    }
    catch (err) {
        return false;
    }
}
export const isTauri = window && '__TAURI_INTERNALS__' in window;