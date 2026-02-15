import { useState, useCallback } from "react";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { MapMarker } from "../../models/Quest";

export const useMapWebsocket = (
  setEntityInfluences: (data: any) => void,
  refetchQuests: () => Promise<any>,
  setPlayerInfo: (data: any) => void,
) => {
  const [stateMarkers, setStateMarkers] = useState<MapMarker[]>([]);

  const handlebtwebsocketmessage = useCallback(
    async (wspayload: any) => {
      const message = wspayload.payload;
      console.log(`[Map] Workaround received new message`, message);

      if (message.Type === MessageType.RefetchQuests) {
        console.log("[Map] refetching quests");
        refetchQuests().then((_) => {
          console.log("[Map] Quests successfully refetched!!");
        });
      } else if (message.Type == MessageType.UpdateQuestProgress) {
        console.log("[Map] updating quest progress", message);
        refetchQuests();
      } else if (message.Type == MessageType.UpdateMapObjects) {
        console.log("[Map] updating map objects", message);
        console.log("[Map] message.Data;", message.Data);

        const markers = message.Data;

        setStateMarkers((prevMarkers) => {
          console.log(
            "[Map] update markers currently we have " +
              prevMarkers.length +
              " stateMarkers",
            markers,
          );

          const newStateMarkers = [...prevMarkers];
          for (const marker of markers) {
            let existingMarker = newStateMarkers.find(
              (m) => m.id === marker.id,
            );
            if (!existingMarker) {
              newStateMarkers.push(marker);
            } else {
              existingMarker.x = marker.x;
              existingMarker.y = marker.y;
              existingMarker.zoneId = marker.zoneId;
              existingMarker.type = marker.type;
              existingMarker.name = marker.name;
            }
            console.log("[Map] updated marker to " + marker.x + "," + marker.y);
          }
          console.log("[Map] newStateMarkers", newStateMarkers);
          return newStateMarkers;
        });
      } else if (message.Type == MessageType.PlayerInfo) {
        console.debug("[Map] PlayerInfo: ", message.Data);
        setPlayerInfo(message.Data);
      } else if (message.Type == MessageType.AllMapObjects) {
        console.log("[Map] AllMapObjects", message.Data);
        const markers = message.Data;

        setStateMarkers((prevMarkers) => {
          console.log("[Map] AllMapObjects - update markers", markers);

          const newStateMarkers = [...prevMarkers];
          for (const marker of markers) {
            let existingMarker = newStateMarkers.find(
              (m) => m.id === marker.id,
            );
            if (!existingMarker) {
              newStateMarkers.push(marker);
            } else {
              existingMarker.x = marker.x;
              existingMarker.y = marker.y;
              existingMarker.zoneId = marker.zoneId;
              existingMarker.type = marker.type;
              existingMarker.name = marker.name;
            }
            console.log("[Map] AllMapObjects - updated marker");
          }
          console.log("[Map] AllMapObjects - newStateMarkers", newStateMarkers);
          return newStateMarkers;
        });
      } else if (message.Type == MessageType.EntityInfluences) {
        console.log("[Map] EntityInfluences", message.Data);
        setEntityInfluences(message.Data);
      }
    },
    [setEntityInfluences, refetchQuests, setPlayerInfo],
  );

  useListen("btwebsocketmessage", handlebtwebsocketmessage);

  return { stateMarkers, setStateMarkers };
};
