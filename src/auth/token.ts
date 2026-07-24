import { invoke } from "@tauri-apps/api/core";
import { CONFIG } from "../config";
import { getBrowserBTToken, setWebsiteBrowserBTToken } from "./browserToken";

const defaultToken = "";

let websiteTokenPromise: Promise<string | undefined> | null = null;

const getWebsiteSessionToken = async (): Promise<string | undefined> => {
  if (!websiteTokenPromise) {
    websiteTokenPromise = fetch(CONFIG.WEBSITE_AUTH_URL, {
      method: "GET",
      credentials: "include",
      headers: {
        Accept: "application/json",
      },
    })
      .then(async (response) => {
        if (!response.ok) return undefined;

        const data = await response.json();
        const token = typeof data?.token === "string" ? data.token : undefined;
        if (token) {
          setWebsiteBrowserBTToken(token);
        }

        return token;
      })
      .catch(() => undefined);
  }

  const token = await websiteTokenPromise;
  if (!token) {
    websiteTokenPromise = null;
  }

  return token;
};

export const getBTToken = async (): Promise<string | undefined> => {
  const isTauri =
    typeof window !== "undefined" && "__TAURI_INTERNALS__" in window;

  if (!isTauri) {
    return getBrowserBTToken() || (await getWebsiteSessionToken());
  }

  try {
    return (await invoke("get_token")) || defaultToken;
  } catch {
    return defaultToken;
  }
};
