import { httpPost } from "../../http/http";

export const toggleScoutWindowAutoOpen = async (autoOpen: boolean) => {
  return await httpPost(`toggle-scout-window`, {
    autoOpen,
  });
};
