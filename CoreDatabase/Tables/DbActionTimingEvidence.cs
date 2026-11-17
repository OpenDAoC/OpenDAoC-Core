using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "actiontimingactionbucket")]
    public sealed class DbActionTimingActionBucket : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,BucketStart")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public DateTime BucketStart { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string CharacterID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CharacterName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string SessionID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 96)] public string ActionKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string ActionName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public int AttemptCount { get; set; }
        [DataElement(AllowDbNull = false)] public int AcceptedCount { get; set; }
        [DataElement(AllowDbNull = false)] public int RejectedCount { get; set; }
        [DataElement(AllowDbNull = false)] public int ModelVersion { get; set; }
        /// <summary>Attempts the launcher client tied to a key press (key telemetry present).</summary>
        [DataElement(AllowDbNull = false)] public int KeyPressCount { get; set; }
        /// <summary>Of those, presses Windows marked as synthetic input.</summary>
        [DataElement(AllowDbNull = false)] public int InjectedCount { get; set; }
        /// <summary>Key presses with a measured hold. Hold times come in about 16 ms steps.</summary>
        [DataElement(AllowDbNull = false)] public int HoldCount { get; set; }
        [DataElement(AllowDbNull = false)] public long HoldSumMs { get; set; }
        [DataElement(AllowDbNull = false)] public double HoldSquareSum { get; set; }
        [DataElement(AllowDbNull = false)] public int Hold0Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Hold1To39Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Hold40To149Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Hold150PlusCount { get; set; }
    }

    [DataTable(TableName = "actiontimingpairbucket")]
    public sealed class DbActionTimingPairBucket : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,BucketStart")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public DateTime BucketStart { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string CharacterID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CharacterName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string SessionID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 64)] public string PairHash { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 96)] public string InitiatorKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 96)] public string FollowerKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string InitiatorName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string FollowerName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public int PairCount { get; set; }
        [DataElement(AllowDbNull = false)] public int AcceptedPairCount { get; set; }
        [DataElement(AllowDbNull = false)] public long GapSumMs { get; set; }
        [DataElement(AllowDbNull = false)] public double GapSquareSum { get; set; }
        [DataElement(AllowDbNull = false)] public int MinimumGapMs { get; set; }
        [DataElement(AllowDbNull = false)] public int MaximumGapMs { get; set; }
        [DataElement(AllowDbNull = false)] public int Gap0To20Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Gap21To50Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Gap51To100Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Gap101To200Count { get; set; }
        [DataElement(AllowDbNull = false)] public int Gap201To350Count { get; set; }
        [DataElement(AllowDbNull = false)] public int ClientClockCount { get; set; }
        [DataElement(AllowDbNull = false)] public int ContinuousSequenceCount { get; set; }
        [DataElement(AllowDbNull = false)] public int ModelVersion { get; set; }
    }

    [DataTable(TableName = "actiontimingchainbucket")]
    public sealed class DbActionTimingChainBucket : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,BucketStart")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public DateTime BucketStart { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string CharacterID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CharacterName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string SessionID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 64)] public string ChainHash { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string ActionChain { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string ActionNamesJson { get; set; } = "[]";
        [DataElement(AllowDbNull = false)] public int ActionCount { get; set; }
        [DataElement(AllowDbNull = false)] public int OccurrenceCount { get; set; }
        [DataElement(AllowDbNull = false)] public int AcceptedCount { get; set; }
        [DataElement(AllowDbNull = false)] public long DurationSumMs { get; set; }
        [DataElement(AllowDbNull = false)] public double DurationSquareSum { get; set; }
        [DataElement(AllowDbNull = false)] public int MinimumDurationMs { get; set; }
        [DataElement(AllowDbNull = false)] public int MaximumDurationMs { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 0)] public string StepGapSumsJson { get; set; } = "[]";
        [DataElement(AllowDbNull = false, Varchar = 0)] public string StepGapSquareSumsJson { get; set; } = "[]";
        [DataElement(AllowDbNull = false)] public int ModelVersion { get; set; }
    }

    /// <summary>Different skills/spells sent within 80 ms steps: the one-key multi-action signal.</summary>
    [DataTable(TableName = "actiontimingburstbucket")]
    public sealed class DbActionTimingBurstBucket : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,BucketStart")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public DateTime BucketStart { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string CharacterID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CharacterName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string SessionID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 64)] public string BurstHash { get; set; } = string.Empty;
        /// <summary>Same for every order of the same actions; BurstCount / sum over SetHash is the order consistency.</summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 64)] public string SetHash { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string ActionChain { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string ActionNamesJson { get; set; } = "[]";
        [DataElement(AllowDbNull = false)] public int ActionCount { get; set; }
        [DataElement(AllowDbNull = false)] public int BurstCount { get; set; }
        [DataElement(AllowDbNull = false)] public int AcceptedCount { get; set; }
        /// <summary>Bursts where every step was at most 50 ms.</summary>
        [DataElement(AllowDbNull = false)] public int TightCount { get; set; }
        /// <summary>Bursts where every action carried the same client tick.</summary>
        [DataElement(AllowDbNull = false)] public int SameTickCount { get; set; }
        [DataElement(AllowDbNull = false)] public long SpanSumMs { get; set; }
        [DataElement(AllowDbNull = false)] public double SpanSquareSum { get; set; }
        [DataElement(AllowDbNull = false)] public int MinimumSpanMs { get; set; }
        [DataElement(AllowDbNull = false)] public int MaximumSpanMs { get; set; }
        [DataElement(AllowDbNull = false)] public int ModelVersion { get; set; }
        /// <summary>Member actions the launcher client tied to a key press.</summary>
        [DataElement(AllowDbNull = false)] public int KeyPressCount { get; set; }
        /// <summary>Of those, presses Windows marked as synthetic input.</summary>
        [DataElement(AllowDbNull = false)] public int InjectedCount { get; set; }
        /// <summary>Member key presses with a measured hold (about 16 ms steps).</summary>
        [DataElement(AllowDbNull = false)] public int HoldCount { get; set; }
        [DataElement(AllowDbNull = false)] public long HoldSumMs { get; set; }
        [DataElement(AllowDbNull = false)] public double HoldSquareSum { get; set; }
        [DataElement(AllowDbNull = false)] public int MinimumHoldMs { get; set; }
        [DataElement(AllowDbNull = false)] public int MaximumHoldMs { get; set; }
        /// <summary>Measured holds under 40 ms: script-like. People hold a key about 50-150 ms.</summary>
        [DataElement(AllowDbNull = false)] public int ShortHoldCount { get; set; }
    }

    [DataTable(TableName = "actiontimingcapture")]
    public sealed class DbActionTimingCapture : DataObject
    {
        [PrimaryKey(AutoIncrement = false)] [DataElement(AllowDbNull = false, IndexColumns = "AccountName,StartedAt", Varchar = 40)] public string ID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string CharacterID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CharacterName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string SessionID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true)] public DateTime StartedAt { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime ExpiresAt { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 100)] public string Reason { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public bool PopulationSample { get; set; }
        [DataElement(AllowDbNull = false)] public int ModelVersion { get; set; }
    }

    [DataTable(TableName = "actiontimingcaptureevent")]
    public sealed class DbActionTimingCaptureEvent : DataObject
    {
        public const long NoClientTimestamp = -1;
        public const int NoGap = -1;

        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "CaptureID,Ordinal")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string CaptureID { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public int Ordinal { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime ObservedAt { get; set; }
        [DataElement(AllowDbNull = false)] public long ServerTimestampMs { get; set; }
        [DataElement(AllowDbNull = false)] public long ClientTimestampMs { get; set; } = NoClientTimestamp;
        [DataElement(AllowDbNull = false)] public int PacketSequence { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 96)] public string ActionKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string ActionName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 96)] public string PacketKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 16)] public string Outcome { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public int GapMs { get; set; } = NoGap;
        [DataElement(AllowDbNull = false)] public bool UsedClientClock { get; set; }
        [DataElement(AllowDbNull = false)] public bool SequenceContinuous { get; set; }
    }

    [DataTable(TableName = "actiontimingrisksummary")]
    public sealed class DbActionTimingRiskSummary : DataObject
    {
        [PrimaryKey(AutoIncrement = false)] [DataElement(AllowDbNull = false, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true)] public DateTime CalculatedAt { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime EvidenceStart { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime EvidenceEnd { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public double EvidenceScore { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public double PopulationPercentile { get; set; }
        [DataElement(AllowDbNull = false)] public bool HasSufficientEvidence { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 96)] public string TopInitiatorKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 96)] public string TopFollowerKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public int InitiatorCount { get; set; }
        [DataElement(AllowDbNull = false)] public int PairCount { get; set; }
        [DataElement(AllowDbNull = false)] public int SessionCount { get; set; }
        [DataElement(AllowDbNull = false)] public double CouplingRate { get; set; }
        [DataElement(AllowDbNull = false)] public double MeanGapMs { get; set; }
        [DataElement(AllowDbNull = false)] public double GapStandardDeviationMs { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 40)] public string ModelVersion { get; set; } = string.Empty;
    }

    [DataTable(TableName = "actiontimingrisksnapshot")]
    public sealed class DbActionTimingRiskSnapshot : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,CalculatedAt")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true)] public DateTime CalculatedAt { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public int WindowHours { get; set; }
        [DataElement(AllowDbNull = false)] public double EvidenceScore { get; set; }
        [DataElement(AllowDbNull = false)] public double PopulationPercentile { get; set; }
        [DataElement(AllowDbNull = false)] public bool HasSufficientEvidence { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 96)] public string TopInitiatorKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 96)] public string TopFollowerKey { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public double CouplingRate { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 40)] public string ModelVersion { get; set; } = string.Empty;
    }

    [DataTable(TableName = "actiontimingcase")]
    public sealed class DbActionTimingCase : DataObject
    {
        public static readonly DateTime NotClosed = new(2000, 1, 1);

        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,OpenedAt")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Index = true, Varchar = 40)] public string Status { get; set; } = "Unreviewed";
        [DataElement(AllowDbNull = false, Varchar = 255)] public string AssignedTo { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public DateTime OpenedAt { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime EvidenceStart { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime EvidenceEnd { get; set; }
        [DataElement(AllowDbNull = false)] public double EvidenceScore { get; set; }
        [DataElement(AllowDbNull = false)] public double PopulationPercentile { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 40)] public string ModelVersion { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string EvidenceSnapshotJson { get; set; } = "{}";
        [DataElement(AllowDbNull = false)] public DateTime ClosedAt { get; set; } = NotClosed;
    }

    [DataTable(TableName = "actiontimingreviewhistory")]
    public sealed class DbActionTimingReviewHistory : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "CaseID,CreatedAt")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true)] public long CaseID { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime CreatedAt { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 255)] public string Reviewer { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 40)] public string PreviousStatus { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 40)] public string NewStatus { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string Note { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string EvidenceSnapshotJson { get; set; } = "{}";
    }

    [DataTable(TableName = "actiontiminglabelrange")]
    public sealed class DbActionTimingLabelRange : DataObject
    {
        [PrimaryKey(AutoIncrement = true)] [DataElement(IndexColumns = "AccountName,StartsAt")] public long ID { get; set; }
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)] public string AccountName { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public DateTime StartsAt { get; set; }
        [DataElement(AllowDbNull = false)] public DateTime EndsAt { get; set; }
        [DataElement(AllowDbNull = false, Varchar = 40)] public string Label { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 0)] public string Note { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false, Varchar = 255)] public string CreatedBy { get; set; } = string.Empty;
        [DataElement(AllowDbNull = false)] public DateTime CreatedAt { get; set; }
    }
}
