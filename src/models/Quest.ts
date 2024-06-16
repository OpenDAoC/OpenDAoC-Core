class Quest {
    id!: number;
    name!: string;
    description!: string;
    steps: QuestStep[] = [];
    category!: string;
    currentStepId!: number;

    isComplete!: boolean;
    isLocked?: boolean;
    showProgressBar?: boolean;

}
class QuestStep {

    id!: number;
    description!: string;
    current!: number;
    max!: number;
    showProgressBar?: boolean;
    isComplete?: boolean;
}