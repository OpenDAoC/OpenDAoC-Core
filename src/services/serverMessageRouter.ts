import { emit as tauriEmit } from "@tauri-apps/api/event";
import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "../http/http";
import { MessageType } from "../websockets/MessageType";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";

function emit(event: string, payload?: any): void {
  if (isTauri) {
    tauriEmit(event, payload);
  } else {
    window.dispatchEvent(new CustomEvent(event, { detail: payload }));
  }
}

export function handleServerMessage(message: any): void {
  if (!message?.Type) {
    console.log("[Realtime] Message without type received");
    return;
  }

  emit("websocketmessage", message);
  console.log("[Realtime] Processing message type:", message.Type);

  switch (message.Type) {
    case MessageType.OpenWindow:
      if (message.Data.Scale) {
        console.log(`[Realtime] opening scale: ${message.Data.Scale}`);
        if (!message.ExtraData) {
          message.ExtraData = {};
        }
        message.ExtraData.scale = message.Data.Scale;
      }
      openWindow(message.Data, message.ExtraData);
      break;
    case MessageType.ClientState:
      console.debug(
        `[Realtime] client state update ${JSON.stringify(message)}`,
      );
      emit("clientstateupdate", { payload: message.Data.state });
      break;
    case MessageType.SpecSwap:
      if (!isTauri) {
        console.warn(
          "[Realtime] SpecSwap received outside Tauri; skipping INI sync.",
        );
        break;
      }

      invoke("handle_spec_swap_ini", {
        characterName: message.Data.characterName,
        previousSpecSwapId: message.Data.previousSpecSwapId,
        newSpecSwapId: message.Data.newSpecSwapId,
      })
        .then((result) => {
          console.log("[Realtime] SpecSwap INI handling result:", result);
          emit("specswapiniupdated", { payload: result });
        })
        .catch((error) => {
          console.error("[Realtime] SpecSwap INI handling failed:", error);
        });
      break;
    case MessageType.AccountHomeUpdate:
      emit("accounthomeupdate", {});
      break;
    default:
      emit("btwebsocketmessage", message);
  }
}
