import { useListen } from "../../hooks/useListen";

export function useCharacterChange(callback: () => void) {
  // Fire whenever the game transitions to the in-game state (ClientState == 4).
  // This fires on every login — including character switches — and is broadcast
  // globally by serverMessageRouter to all Tauri windows via clientstateupdate.
  useListen("clientstateupdate", (event: any) => {
    const state = event?.payload?.payload;
    if (state === 4) {
      callback();
    }
  });
}
