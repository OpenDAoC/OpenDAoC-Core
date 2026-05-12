import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "../../http/http";

export const openWindow = async (dto: Dto, extraData?: any) => {
  console.log(
    `[${new Date().toISOString()}] openWindow Rust ${dto.WindowName}`,
    extraData,
  );

  if (!isTauri) {
    console.warn("[WindowHandler] openWindow called outside Tauri", {
      dto,
      extraData,
    });
    return;
  }

  try {
    const rustExtraData =
      extraData == null
        ? undefined
        : "payload" in extraData
          ? extraData
          : "scale" in extraData
            ? {
                scale: extraData.scale,
                payload: Object.fromEntries(
                  Object.entries(extraData).filter(([key]) => key !== "scale"),
                ),
              }
            : { payload: extraData };

    console.log("[WindowHandler] invoking open_webview_window", {
      dto,
      rustExtraData,
    });
    // Mapping to Rust command arguments: dto, extra_data
    // Tauri typically handles camelCase serialization for arguments.
    // We pass the structure that matches OpenWindowDto and OpenWindowExtra
    await invoke("open_webview_window", {
      dto: dto,
      extraData: rustExtraData,
    });
  } catch (e) {
    console.error(`[WindowHandler] got error opening ${dto.WindowName}: ${e}`);
  }
};

class Dto {
  WindowName!: string;
}
