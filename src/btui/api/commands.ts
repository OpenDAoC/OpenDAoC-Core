import { httpGet } from "../../http/http";

export interface CommandInfo {
  command: string;
  privLevel: number;
  description: string;
  usage: string[];
}

export interface AvailableCommandsResponse {
  success: boolean;
  privLevel: number;
  commands: CommandInfo[];
  error?: string;
}

export const getAvailableCommands =
  async (): Promise<AvailableCommandsResponse> => {
    return await httpGet("commands/available");
  };
