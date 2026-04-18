import { httpPost } from "../../http/http";
import { Macro } from "../macros";

export interface CreateMacroResponse {
  success?: boolean;
  objectId?: string;
  error?: string;
}

export const createMacro = async (
  currentMacro: Macro,
): Promise<CreateMacroResponse> => {
  return (await httpPost(`macros/create`, currentMacro)) as CreateMacroResponse;
};
