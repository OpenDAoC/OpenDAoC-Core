using DOL.Database.Attributes;

namespace DOL.Database;

[DataTable(TableName = "DOLCharactersXQuestDirector")]
public sealed class DbCharacterXQuestDirector : DataObject
{
    private string _characterId;
    private string _questId;
    private int _definitionVersion;
    private string _currentStepId;
    private int _runtimeStatus;
    private int _completionCount;
    private string _variablesJson;
    private string _progressJson;
    private string _selectedRewardItemId;
    private string _terminalReason;
    private string _scheduledActionsJson;

    [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
    public string CharacterId { get => _characterId; set { Dirty = true; _characterId = value; } }

    [DataElement(AllowDbNull = false, Index = true, Varchar = 128)]
    public string QuestId { get => _questId; set { Dirty = true; _questId = value; } }

    [DataElement(AllowDbNull = false)]
    public int DefinitionVersion { get => _definitionVersion; set { Dirty = true; _definitionVersion = value; } }

    [DataElement(AllowDbNull = false, Varchar = 128)]
    public string CurrentStepId { get => _currentStepId; set { Dirty = true; _currentStepId = value; } }

    [DataElement(AllowDbNull = false)]
    public int RuntimeStatus { get => _runtimeStatus; set { Dirty = true; _runtimeStatus = value; } }

    [DataElement(AllowDbNull = false)]
    public int CompletionCount { get => _completionCount; set { Dirty = true; _completionCount = value; } }

    // No Varchar cap: the SQL provider creates TEXT, matching other JSON rows.
    [DataElement(AllowDbNull = true)]
    public string VariablesJson { get => _variablesJson; set { Dirty = true; _variablesJson = value; } }

    [DataElement(AllowDbNull = true)]
    public string ProgressJson { get => _progressJson; set { Dirty = true; _progressJson = value; } }

    [DataElement(AllowDbNull = true, Varchar = 255)]
    public string SelectedRewardItemId { get => _selectedRewardItemId; set { Dirty = true; _selectedRewardItemId = value; } }

    [DataElement(AllowDbNull = true)]
    public string TerminalReason { get => _terminalReason; set { Dirty = true; _terminalReason = value; } }

    [DataElement(AllowDbNull = true)]
    public string ScheduledActionsJson { get => _scheduledActionsJson; set { Dirty = true; _scheduledActionsJson = value; } }
}
