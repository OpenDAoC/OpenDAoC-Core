import SelectedMapMarker from "../components/SelectedMapMarker";
import { MapMarker } from "../../models/Quest";
import { ZoneEchoMob, LootRecommendation } from "../api/player";

interface RightSidePanelProps {
  customRightSide: string;
  selectedMarker: MapMarker | undefined;
  echoesOfZone: ZoneEchoMob[];
  lootRecommendations: LootRecommendation[];
  playerInfo: any;
  getInfluence: (oid: string) => any;
  setCustomRightSide: (value: string) => void;
  setSelectedMarker: (marker: MapMarker | undefined) => void;
}

const RightSidePanel: React.FC<RightSidePanelProps> = ({
  customRightSide,
  selectedMarker,
  echoesOfZone,
  lootRecommendations,
  playerInfo,
  getInfluence,
  setCustomRightSide,
  setSelectedMarker,
}) => {
  if (selectedMarker) {
    return (
      <div className="w-[400px]">
        <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
          <button onClick={() => setSelectedMarker(undefined)}>
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-6"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="leading-none">
            <div className=" mb-px ysabeauBold text-base leading-none ">
              {selectedMarker?.name}
            </div>
          </div>
        </div>
        <div>
          <div>
            <SelectedMapMarker
              mapMarker={selectedMarker}
              getInfluence={getInfluence}
            />
          </div>
        </div>
      </div>
    );
  }

  if (customRightSide === "echoes") {
    return (
      <div className="w-[400px]">
        <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
          <button onClick={() => setCustomRightSide("")}>
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-6"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="leading-none">
            <div className=" mb-px ysabeauBold text-base leading-none ">
              Echoes of {playerInfo?.zoneName}
            </div>
          </div>
        </div>
        <div>
          <div>
            {echoesOfZone.map((echo) => (
              <div key={echo.mobName}>{echo.mobName}</div>
            ))}
          </div>
        </div>
      </div>
    );
  }

  if (customRightSide === "loot") {
    return (
      <div className="w-[400px]">
        <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
          <button onClick={() => setCustomRightSide("")}>
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-6"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="leading-none">
            <div className=" mb-px ysabeauBold text-base leading-none ">
              Loot of {playerInfo?.zoneName}
            </div>
          </div>
        </div>
        <div>
          <div>
            <div> {lootRecommendations.length} </div>
            {lootRecommendations.map((rec, index) => (
              <div key={index}>{rec.mobName}</div>
            ))}
          </div>
        </div>
      </div>
    );
  }

  return null;
};

export default RightSidePanel;
