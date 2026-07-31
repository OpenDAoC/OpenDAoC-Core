import { httpPost } from "../../http/http";

export const toggleBtuiMenuOnLogin = async (btuiMenuEnabled: boolean) => {
  return await httpPost(`toggle-btui-menu`, {
    btuiMenuEnabled,
  });
};
