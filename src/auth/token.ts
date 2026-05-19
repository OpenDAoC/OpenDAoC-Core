import { invoke } from "@tauri-apps/api/core";
import { getCookie } from "../util";

const defaultToken =
  " .eyJleHAiOjE3NjM0MTU2OTcsImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuOC4yIn0.g6-_UrS_b3nqmFUuquV2vmzguSbY2lHfShN3KrRJg32Nbig5XsXhLHSZce6SHBv3DyxF_XMdcGtgF7Z4IhSx_x8OjFx9HK5lj0_XlmndS7eoo2RAp2SAN2xmCm7n4ScIUZABk6U4lMEnbccacbUfcXNsToIJP7mVci_vpgmr_InU_Hn38QgTyLw5aEwyLzzfrEWrzr9kUFzL0D-4heXPsmJ0dpad7uqM7sYsuSnBHhjASqZPaMHDkU-Jg0cZDHamWAbkcmezC0SBZFHXSkHY_M3DrUcCgizBK8atNk0FgY7hZVVmsJdwxzZS7nWOK1H1gZpoy61a91LF3Z3fviJQ";

export const getBTToken = async (): Promise<string | undefined> => {
  const isTauri =
    typeof window !== "undefined" && "__TAURI_INTERNALS__" in window;

  if (!isTauri) {
    return getCookie("auth_token");
  }

  try {
    return (await invoke("get_token")) || defaultToken;
  } catch {
    return defaultToken;
  }
};
