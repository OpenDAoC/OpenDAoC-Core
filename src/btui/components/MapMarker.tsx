import { useMemo } from "react";
import { MapMarker } from "../../models/Quest";
import ItemTooltip from "./ItemTooltip";
import { getItemImageUrl2 } from "../../util";
import Tooltip from "rc-tooltip";

interface Props {
    children?: React.ReactElement;
    marker: MapMarker;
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
    LootRecommendation = "LootRecommendation"
}
export default function UIMapMarker({ marker, setSelectedMarker, width = 40 }: Props) {


    //const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);
    const drawCoords = useMemo(() => {


        var x = (588 * (marker.x / 65536));
        var y = (588 * (marker.y / 65536));

        return {
            x, y
        }
    }, [marker, marker.x, marker.y]);
    const getKeepPathSrc = (marker: MapMarker) => {
        if (marker.metadata?.isPortalKeep) {
            switch (marker.metadata?.realm) {
                case 1:
                    return `/client/maps/objects/AlbionPortalKeep.png`;
                case 2:
                    return `/client/maps/objects/MidgardPortalKeep.png`;
                case 3:
                    return `/client/maps/objects/HiberniaPortalKeep.png`;
            }
        }
        switch (marker.metadata?.realm) {
            case 1:
                return `/client/maps/objects/AlbKeep.png`;
            case 2:
                return `/client/maps/objects/MidgardKeep.png`;
            case 3:
                return `/client/maps/objects/HiberniaKeep.png`;
        }
        return `/client/maps/objects/${marker.imagePath}`;
    }
    switch (marker.type) {
        case MapMarkerType.MainPlayer:
            return <div key={marker.id} className="bg-black absolute text-sm border-neutral-200 border-2 " style={{ zIndex: 3, left: `${drawCoords.x}px`, top: `${drawCoords.y}px`, width: `${width * 0.15}px`, height: `${width * 0.15}px`, transform: "translateX(-50%) translateY(-50%)", borderRadius: "500px", transition: "all 0.2s ease" }}>

            </div>

        case MapMarkerType.QuestAccept:
            return (
                <div key={marker.id} onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim " style={{ zIndex: 2, width: `${width}px`, "height": `${width}px`, "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2" style={{ textShadow: "red 1px 0 10px" }}>!</div>
                </div >
            )
        case MapMarkerType.QuestFinish:
            return (
                <div key={marker.id} onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim" style={{ zIndex: 2, width: `${width}px`, "height": `${width}px`, "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2">?</div>
                </div >
            )
        case MapMarkerType.Town:
            if (!marker.imagePath) return null;
            return (
                <div key={marker.id}
                    onClick={() => setSelectedMarker(marker)}
                    className="town-marker-container"
                    style={{
                        position: "absolute",
                        left: `${drawCoords.x - 0}px`,
                        top: `${drawCoords.y - 0}px`,
                        transform: "translateX(-50%) translateY(-50%)",
                        width: `${width}px`, // Town markers are larger than regular markers
                        height: "auto",
                        filter: "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
                        borderRadius: "10px",
                        overflow: "hidden",
                        transition: "all 0.3s ease",
                        zIndex: 1
                    }}
                >
                    <img
                        src={`/client/maps/objects/${marker.imagePath}`}
                        alt="Town"
                        style={{
                            width: "100%",
                            height: "auto",
                            display: "block"
                        }}
                    />
                </div>
            )
        case MapMarkerType.Keep:
            return (
                <div key={marker.id}
                    onClick={() => setSelectedMarker(marker)}
                    className="keep-marker-container"
                    style={{
                        overflow: "hidden",
                        transition: "all 0.3s ease",
                        zIndex: 1
                    }}
                >
                    {marker.metadata?.inCombat && (<img src={"/client/maps/objects/fire.png"} className="flameAnim" alt="fire" style={{
                        position: "absolute",
                        left: `${drawCoords.x - 0}px`,
                        top: `${drawCoords.y - 30}px`,
                        transform: "translateX(-50%) translateY(-50%)",
                        width: `${width * 2}px`, // Town markers are larger than regular markers
                        height: "auto",
                        display: "block",
                        zIndex: 2
                    }} />)}
                    <img
                        src={getKeepPathSrc(marker)}
                        alt="Town"
                        style={{
                            position: "absolute",
                            left: `${drawCoords.x - 0}px`,
                            top: `${drawCoords.y - 0}px`,
                            transform: "translateX(-50%) translateY(-50%)",
                            width: `${width * 2}px`, // Town markers are larger than regular markers
                            height: "auto",
                            display: "block",
                            filter: "drop-shadow(0 0 1px rgba(0, 0, 255, 1)) drop-shadow(0 0 5px rgba(0, 0, 255, 0.5))",
                            zIndex: 3
                        }}
                    />
                </div>
            )
        case MapMarkerType.LootRecommendation:
            return <div key={marker.id} className="bg-black absolute text-sm border-neutral-200 " style={{ zIndex: 3, left: `${drawCoords.x}px`, top: `${drawCoords.y}px`, width: `${32}px`, height: `${32}px`, transform: "translateX(-50%) translateY(-50%)", transition: "all 0.2s ease" }}>
              
                <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={12} showIcon={false} item={marker.metadata.item} />}>
                    <div className="flex justify-start items-center w-full h-full">
                        <div style={{ background: getItemImageUrl2(marker.metadata.item.model, 1) }} className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"></div>
                   
                    </div>
                </Tooltip>

            </div>

    }
    return (
        <div className="bg-red-500 text-white" key={marker.id} >not set {marker.type}</div>
    )

}
