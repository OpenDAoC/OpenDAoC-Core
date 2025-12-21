import { invoke } from "@tauri-apps/api/core";

export const openWindow = async (dto: Dto, extraData?: any) => {
  console.log(
    `[${new Date().toISOString()}] openWindow Rust ${dto.WindowName}`,
  );
  try {
    // Mapping to Rust command arguments: dto, extra_data
    // Tauri typically handles camelCase serialization for arguments.
    // We pass the structure that matches OpenWindowDto and OpenWindowExtra
    await invoke("open_webview_window", {
      dto: dto,
      extraData: extraData,
    });
  } catch (e) {
    console.error(`[WindowHandler] got error opening ${dto.WindowName}: ${e}`);
  }
};

class Dto {
  WindowName!: string;
}
