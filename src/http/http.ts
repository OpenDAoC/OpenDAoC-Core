import { getApiUrl } from "../config";
import { getBTToken } from "../auth/token";
import { fetch as tauriFetch } from "@tauri-apps/plugin-http";

export const httpGet = async (url: string) => {
  const fullUrl = getApiUrl(url);

  const token = await getBTToken();
  if (isInExecutable()) {
    const response = await tauriFetch(fullUrl, {
      method: "GET",
      headers: { BT: token ?? "" },
    });
    return await response.json();
  } else {
    let response = await fetch(fullUrl, {
      method: "GET",
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
    });
    const data = await response.json();
    console.log("dataaaaa", data);
    return data;
  }
};
export const httpPost = async (
  url: string,
  bodyData: any,
  options?: { signal?: AbortSignal },
) => {
  const fullUrl = getApiUrl(url);
  console.log("fullUrl", fullUrl);

  const token = await getBTToken();
  if (isInExecutable()) {
    const response = await tauriFetch(fullUrl, {
      method: "POST",
      body: JSON.stringify(bodyData),
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
      signal: options?.signal,
    });
    const data = await response.json();
    return data;
  } else {
    const response = await fetch(fullUrl, {
      method: "POST",
      body: JSON.stringify(bodyData),
      headers: {
        "Content-type": "application/json; charset=UTF-8",
        BT: token ?? "",
      },
      signal: options?.signal,
    });
    const data = await response.json();
    return data;
  }
};
export const isInExecutable = () => {
  const win: any = window;
  try {
    return "__TAURI_INTERNALS__" in win;
  } catch (err) {
    return false;
  }
};
export const isTauri = window && "__TAURI_INTERNALS__" in window;
