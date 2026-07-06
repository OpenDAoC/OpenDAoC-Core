import { httpPost } from "../../http/http";

export const toggleTips = async (tipsEnabled: boolean) => {
  return await httpPost(`toggle-tips`, {
    tipsEnabled,
  });
};
