import { useMemo } from "react";
import { MapMarker } from "../../models/Quest";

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
    Town = "Town"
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
    switch (marker.type) {
        case MapMarkerType.MainPlayer:
            return <div className="bg-purple-500 absolute text-sm" style={{ zIndex: 5000, left: `${drawCoords.x}px`, top: `${drawCoords.y}px`, width: `${width * 0.25}px`, height: `${width * 0.25}px`, transform: "translateX(-50%) translateY(-50%)", borderRadius: "500px", transition: "all 0.2s ease" }}>{marker.name}</div>

        case MapMarkerType.QuestAccept:
            return (
                <div onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim2 border border-black" style={{ background: "rgba(0, 0, 0, 0.3)", width: `${width}px`, "height": `${width}px`, "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2">!</div>
                </div >
            )
        case MapMarkerType.QuestFinish:
            return (
                <div onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim2 border border-black" style={{ background: "rgba(0, 0, 0, 0.3)", width: `${width}px`, "height": `${width}px`, "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2">?</div>
                </div >
            )
        case MapMarkerType.Town:
            return (
                <div 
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
                        zIndex: 10   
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
    }
    return (
        <div className="bg-red-500 text-white p-2">not set {marker.type}</div>
    )

}
