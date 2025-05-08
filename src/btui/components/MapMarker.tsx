import { useMemo } from "react";
import { MapMarker } from "../../models/Quest";

interface Props {
    children?: React.ReactElement;
    marker: MapMarker;
    setSelectedMarker: (marker: MapMarker) => void;
}
export enum MapMarkerType {
    QuestAccept = "QuestAccept",
    QuestFinish = "QuestFinish",
    MainPlayer = "MainPlayer",
    QuestStepGoal = "QuestStepGoal"
}
export default function UIMapMarker({ marker, setSelectedMarker }: Props) {


    //const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);
    const drawCoords = useMemo(() => {


        var x = (588 * (marker.x / 65536));
        var y = (588 * (marker.y / 65536));

        return {
            x, y
        }
    }, [marker]);
    switch (marker.type) {
        case MapMarkerType.MainPlayer:
            return   <div className="bg-purple-500 absolute text-sm" style={{zIndex: 5000, left: `${drawCoords.x}px`, top: `${drawCoords.y}px`, width:"10px", height:"10px", transform: "translateX(-50%) translateY(-50%)", borderRadius:"500px", transition: "all 0.2s ease"}}>{marker.name}</div>

        case MapMarkerType.QuestAccept:
            return (
                <div onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim2 border border-black" style={{ background: "rgba(0, 0, 0, 0.3)", width: "40px", "height": "40px", "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2">!</div>
                </div >
            )
        case MapMarkerType.QuestFinish:
            return (
                <div onClick={() => setSelectedMarker(marker)} className=" rounded-full cursor-pointer  handInAnim2 border border-black" style={{ background: "rgba(0, 0, 0, 0.3)", width: "40px", "height": "40px", "position": "absolute", "left": `${drawCoords.x - 0}px`, "top": `${drawCoords.y - 0}px`, "transform": "translateX(-50%) translateY(-50%)" }} >
                    <div className="text-yellow-400 text-3xl alignMiddle2">?</div>
                </div >
            )
    }
    return (
        <div>not set {marker.type}</div>
    )

}
