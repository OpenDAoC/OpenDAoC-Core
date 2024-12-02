class Quest {
    id!: number;
    name!: string;
    description!: string;
    playerRequirementText?: string;
    steps: QuestStep[] = [];
    category!: string;
    currentStepId!: number;

    isComplete!: boolean;
    isLocked?: boolean;
    playerHas?: boolean;
    showProgressBar?: boolean;
    expReward?: number;
    moneyReward?: number;
    finishType?: number;
    isFinished?: boolean;
    position?: number;
    minLevel?: number;
    maxLevel?: number;

    nameColor?: string;

}
class QuestStep {

    id!: number;
    description!: string;
    current!: number;
    max!: number;
    showProgressBar?: boolean;
    isComplete?: boolean;
}