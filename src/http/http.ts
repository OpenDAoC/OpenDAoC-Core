import { Body, getClient } from "@tauri-apps/api/http";
import { getBTToken } from "../main";

export const httpGet = async (url: string) => {

    const token = await getBTToken();
    if (window.__TAURI__) {
        const client = await getClient();
        const { data } = await client.get(url, {
            headers: { "BT": token }
        });
        return data;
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
    const body = Body.json(bodyData);
    const token = await getBTToken();
    if (window.__TAURI__) {
        const client = await getClient();
        const { data } = await client.post(url, body, {
            headers: { "BT": token }
        });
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