import DetailedQuest from "../components/DetailedQuest";
import DetailedQuestNew from "../components/DetailedQuestNew";
import DetailedQuestMobslaying from "../components/DetailedQuestMobslaying";
import DetailedQuestMobslayingContainer from "../components/DetailedQuestMobslayingContainer";
import { Quest, MapMarker } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";

interface QuestDetailViewProps {
  selectedQuest: Quest;
  refetchQuests: () => Promise<any>;
  onClickBack: () => void;
  inventoryItems: any[];
  questMapMarkers: MapMarker[];
  onSelectQuest: (quest: Quest) => void;
  playerInfo: any;
  allZones: MapZone[];
  allQuests: Quest[];
  setOverrideMapZone: (zone: MapZone) => void;
}

const QuestDetailView: React.FC<QuestDetailViewProps> = ({
  selectedQuest,
  refetchQuests,
  onClickBack,
  inventoryItems,
  questMapMarkers,
  onSelectQuest,
  playerInfo,
  allZones,
  allQuests,
  setOverrideMapZone,
}) => {
  if (selectedQuest?.customDesign === "new") {
    return (
      <DetailedQuestNew
        refetchQuests={refetchQuests}
        onClickBack={onClickBack}
        quest={selectedQuest}
        inventoryItems={inventoryItems}
      />
    );
  }

  if (selectedQuest?.category === "Mob Tasks") {
    return (
      <DetailedQuestMobslaying
        questMapMarkers={questMapMarkers}
        onSelectQuest={onSelectQuest}
        refetchQuests={refetchQuests}
        playerInfo={playerInfo}
        onClickBack={onClickBack}
        allZones={allZones}
        quest={selectedQuest}
        allQuests={allQuests}
        inventoryItems={inventoryItems}
        setOverrideMapZone={setOverrideMapZone}
      />
    );
  }

  if (selectedQuest?.customDesign === "mobslaying") {
    return (
      <DetailedQuestMobslayingContainer
        onSelectQuest={onSelectQuest}
        refetchQuests={refetchQuests}
        playerInfo={playerInfo}
        onClickBack={onClickBack}
        quest={selectedQuest}
        allQuests={allQuests}
        inventoryItems={inventoryItems}
      />
    );
  }

  return (
    <DetailedQuest
      refetchQuests={refetchQuests}
      onClickBack={onClickBack}
      quest={selectedQuest}
      inventoryItems={inventoryItems}
    />
  );
};

export default QuestDetailView;
