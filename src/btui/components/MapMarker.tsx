import { useMemo } from "react";
import { MapMarker } from "../../models/Quest";
import ItemTooltip from "./ItemTooltip";
import { getItemImageUrl2 } from "../../util";
import Tooltip from "rc-tooltip";
import { MapZone } from "../../models/MapZone";
import { usePlayerInfo } from "./PlayerInfoProvider";

interface Props {
  children?: React.ReactElement;
  marker: MapMarker;
  currentMap?: MapZone;
  setSelectedMarker: (marker: MapMarker) => void;
  width?: number; // Optional width parameter for the marker
}
export enum MapMarkerType {
  QuestAccept = "QuestAccept",
  QuestFinish = "QuestFinish",
  MainPlayer = "MainPlayer",
  QuestStepGoal = "QuestStepGoal",
  Town = "Town",
  Keep = "Keep",
  PortCamp = "PortCamp",
  LootRecommendation = "LootRecommendation",
  Boss = "Boss",
  EchoCamp = "EchoCamp",
}
export default function UIMapMarker({
  currentMap,
  marker,
  setSelectedMarker,
  width = 40,
}: Props) {
  const { playerInfo } = usePlayerInfo();
  //const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);
  const drawCoords = useMemo(() => {
    // Priority 1: server-sent map area bounds (for dungeons where content != full zone space)
    if (
      marker.mapAreaWidth != null &&
      marker.mapAreaWidth > 0 &&
      marker.mapAreaX != null &&
      marker.mapAreaY != null
    ) {
      const mapAreaH = marker.mapAreaHeight ?? marker.mapAreaWidth; // fallback to width if height not provided
      return {
        x: ((marker.x - marker.mapAreaX) / marker.mapAreaWidth) * 588,
        y: ((marker.y - marker.mapAreaY) / mapAreaH) * 588,
      };
    }
    // Priority 2: zone_data.json MapFix values (e.g. cities like Camelot/Jordheim)
    if (
      currentMap &&
      marker &&
      currentMap?.MapFixStartX &&
      currentMap?.MapFixWidth &&
      currentMap?.MapFixStartY
    ) {
      let fixX =
        (marker.x - currentMap?.MapFixStartX) / currentMap?.MapFixWidth;
      let fixY =
        (marker.y - currentMap?.MapFixStartY) / currentMap?.MapFixWidth;
      var x = 588 * fixX;
      var y = 588 * fixY;

      return {
        x,
        y,
      };
    } else {
      // Priority 3: zone fills full space (overworld — 0..zoneWidth maps to 0..588px)
      const zoneW =
        marker.zoneWidth && marker.zoneWidth > 0 ? marker.zoneWidth : 65536;
      const zoneH =
        marker.zoneHeight && marker.zoneHeight > 0 ? marker.zoneHeight : 65536;
      const scale = Math.min(588 / zoneW, 588 / zoneH);
      const offsetX = (588 - zoneW * scale) / 2;
      const offsetY = (588 - zoneH * scale) / 2;
      var x = offsetX + marker.x * scale;
      var y = offsetY + marker.y * scale;

      return {
        x,
        y,
      };
    }
  }, [
    marker.x,
    marker.y,
    marker.zoneWidth,
    marker.zoneHeight,
    marker.mapAreaX,
    marker.mapAreaY,
    marker.mapAreaWidth,
    marker.mapAreaHeight,
    currentMap,
  ]);
  const getKeepPathSrc = (marker: MapMarker) => {
    if (marker.metadata?.isPortalKeep) {
      switch (marker.metadata?.realm) {
        case 1:
          return `/client/maps/objects/keep_alb.png`;
        case 2:
          return `/client/maps/objects/keep_mid.png`;
        case 3:
          return `/client/maps/objects/keep_hib.png`;
      }
    }
    switch (marker.metadata?.realm) {
      case 0:
        return `/client/maps/objects/keep_none.png`;
      case 1:
        return `/client/maps/objects/keep_alb.png`;
      case 2:
        return `/client/maps/objects/keep_mid.png`;
      case 3:
        return `/client/maps/objects/keep_hib.png`;
    }
    return `/client/maps/objects/${marker.imagePath}`;
  };
  const getKeepDropShadow = (_marker: MapMarker) => {
    /*
                switch (marker.metadata?.realm) {
                    case 1:
                        return "invert(16%) sepia(100%) saturate(5288%) hue-rotate(359deg) brightness(145%) contrast(125%)";
                    case 2:
                        return "invert(9%) sepia(100%) saturate(7457%) hue-rotate(248deg) brightness(141%) contrast(143%)";
                    case 3:
                        return "invert(51%) sepia(52%) saturate(2124%) hue-rotate(83deg) brightness(183%) contrast(120%)";
                }
                return "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))";*/
    return "";
    /*
        switch (marker.metadata?.realm) {
            case 1:
                return "drop-shadow(0 0 1px rgba(255, 0, 0, 1)) drop-shadow(0 0 5px rgba(255, 0, 0, 0.5))";
            case 2:
                return "drop-shadow(0 0 1px rgba(0, 0, 255, 1)) drop-shadow(0 0 5px rgba(0, 0, 255, 0.5))";
            case 3:
                return "drop-shadow(0 0 1px rgba(0, 255, 0, 1)) drop-shadow(0 0 5px rgba(0, 255, 0, 0.5))";
        }
        return "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))";*/
  };
  switch (marker.type) {
    case MapMarkerType.MainPlayer:
      return (
        <div
          key={marker.id}
          className="bg-black absolute text-sm border-neutral-200 border-2 "
          style={{
            zIndex: 3,
            left: `${drawCoords.x}px`,
            top: `${drawCoords.y}px`,
            width: `${width * 0.15}px`,
            height: `${width * 0.15}px`,
            transform: "translateX(-50%) translateY(-50%)",
            borderRadius: "500px",
            transition: "all 0.2s ease",
          }}
        ></div>
      );

    case MapMarkerType.QuestAccept:
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className=" rounded-full cursor-pointer  handInAnim "
          style={{
            zIndex: 2,
            width: `${width}px`,
            height: `${width}px`,
            position: "absolute",
            left: `${drawCoords.x - 0}px`,
            top: `${drawCoords.y - 0}px`,
            transform: "translateX(-50%) translateY(-50%)",
          }}
        >
          <div
            className="text-yellow-400 text-3xl alignMiddle2"
            style={{ textShadow: "red 1px 0 10px" }}
          >
            !
          </div>
        </div>
      );
    case MapMarkerType.QuestFinish:
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className=" rounded-full cursor-pointer  handInAnim"
          style={{
            zIndex: 2,
            width: `${width}px`,
            height: `${width}px`,
            position: "absolute",
            left: `${drawCoords.x - 0}px`,
            top: `${drawCoords.y - 0}px`,
            transform: "translateX(-50%) translateY(-50%)",
          }}
        >
          <div className="text-yellow-400 text-3xl alignMiddle2">?</div>
        </div>
      );
    case MapMarkerType.Town:
      if (!marker.imagePath) return null;
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className="town-marker-container"
          style={{
            position: "absolute",
            left: `${drawCoords.x - 0}px`,
            top: `${drawCoords.y - 0}px`,
            transform: "translateX(-50%) translateY(-50%)",
            width: `${width}px`, // Town markers are larger than regular markers
            height: "auto",
            filter:
              "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
            borderRadius: "10px",
            overflow: "hidden",
            transition: "all 0.3s ease",
            zIndex: 1,
          }}
        >
          <img
            src={`/client/maps/objects/${marker.imagePath}`}
            alt="Town"
            style={{
              width: "100%",
              height: "auto",
              display: "block",
            }}
          />
        </div>
      );
    case MapMarkerType.PortCamp:
      if (!marker.imagePath) return null;
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className="port-camp-marker-container"
          style={{
            position: "absolute",
            left: `${drawCoords.x - 0}px`,
            top: `${drawCoords.y - 0}px`,
            transform: "translateX(-50%) translateY(-50%)",
            width: `${width}px`, // Town markers are larger than regular markers
            height: "auto",
            filter:
              "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
            borderRadius: "10px",
            overflow: "hidden",
            transition: "all 0.3s ease",
            zIndex: 1,
          }}
        >
          <img
            src={`/client/maps/objects/spawncamp.png`}
            alt="Port Camp"
            style={{
              width: "100%",
              height: "auto",
              display: "block",
            }}
          />
        </div>
      );
    case MapMarkerType.Keep:
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className="keep-marker-container"
          style={{
            overflow: "hidden",
            transition: "all 0.3s ease",
            zIndex: 1,
          }}
        >
          {marker.metadata?.inCombat && (
            <img
              src={"/client/maps/objects/fire.png"}
              className="flameAnim"
              alt="fire"
              style={{
                position: "absolute",
                left: `${drawCoords.x - 0}px`,
                top: `${drawCoords.y - 30}px`,
                transform: "translateX(-50%) translateY(-50%)",
                width: `${width * 2}px`, // Town markers are larger than regular markers
                height: "auto",
                display: "block",
                zIndex: 2,
              }}
            />
          )}
          <img
            src={getKeepPathSrc(marker)}
            alt={`Keep ${marker.name} ${marker.metadata?.realm}`}
            style={{
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
              width: `${width * 2}px`, // Town markers are larger than regular markers
              height: "auto",
              display: "block",
              filter: getKeepDropShadow(marker),
              zIndex: 3,
            }}
          />
        </div>
      );
    case MapMarkerType.LootRecommendation:
      return (
        <div
          key={marker.id}
          className="bg-black absolute text-sm border-neutral-200 "
          style={{
            zIndex: 3,
            left: `${drawCoords.x}px`,
            top: `${drawCoords.y}px`,
            width: `${32}px`,
            height: `${32}px`,
            transform: "translateX(-50%) translateY(-50%)",
            transition: "all 0.2s ease",
          }}
        >
          <Tooltip
            overlayClassName="pop-in pointer-events-none"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            overlay={
              <ItemTooltip
                playerLevel={playerInfo ? playerInfo.level : 12}
                showIcon={false}
                item={marker.metadata.item}
              />
            }
          >
            <div className="flex justify-start items-center w-full h-full">
              <div
                style={{
                  background: getItemImageUrl2(marker.metadata.item.model, 1),
                }}
                className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"
              ></div>
            </div>
          </Tooltip>
        </div>
      );

    case MapMarkerType.Boss:
      return (
        <div
          key={marker.id}
          className="bg-black absolute   border-neutral-200 px-2 "
          style={{
            zIndex: 3,
            left: `${drawCoords.x}px`,
            top: `${drawCoords.y}px`,
            transform: "translateX(-50%) translateY(-50%)",
            transition: "all 0.2s ease",
            fontSize: "0.75em",
          }}
        >
          {marker.name}
        </div>
      );
    case MapMarkerType.EchoCamp:
      return (
        <div
          key={marker.id}
          onClick={() => setSelectedMarker(marker)}
          className="port-camp-marker-container"
          style={{
            position: "absolute",
            left: `${drawCoords.x - 0}px`,
            top: `${drawCoords.y - 0}px`,
            transform: "translateX(-50%) translateY(-50%)",
            width: `${width}px`, // Town markers are larger than regular markers
            height: "auto",
            filter:
              "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
            borderRadius: "10px",
            overflow: "hidden",
            transition: "all 0.3s ease",
            zIndex: 1,
          }}
        >
          <img
            src={`/client/maps/objects/lostsouls.png`}
            alt="Port Camp"
            style={{
              width: "100%",
              height: "auto",
              display: "block",
            }}
          />
        </div>
      );
  }
  return <div className="bg-red-500 text-white" key={marker.id}></div>;
}
