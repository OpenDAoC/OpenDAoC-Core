import { invoke } from "@tauri-apps/api/core";
import { CONFIG } from "../config";
import { getBrowserBTToken, setWebsiteBrowserBTToken } from "./browserToken";

const defaultToken =
  " .eyJleHAiOjE3NjM0MTU2OTcsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuOC4yIn0.g6-_UrS_b3nqmFUuquV2vmzguSbY2lHfShN3KrRJg32Nbig5XsXhLHSZce6SHBv3DyxF_XMdcGtgF7Z4IhSx_x8OjFx9HK5lj0_XlmndS7eoo2RAp2SAN2xmCm7n4ScIUZABk6U4lMEnbccacbUfcXNsToIJP7mVci_vpgmr_InU_Hn38QgTyLw5aEwyLzzfrEWrzr9kUFzL0D-4heXPsmJ0dpad7uqM7sYsuSnBHhjASqZPaMHDkU-Jg0cZDHamWAbkcmezC0SBZFHXSkHY_M3DrUcCgizBK8atNk0FgY7hZVVmsJdwxzZS7nWOK1H1gZpoy61a91LF3Z3fviJQ";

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
