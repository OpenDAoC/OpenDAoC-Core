using System;
using DOL.Database.Attributes;

namespace DOL.Database;

// Scheduled availability is independent of the online-only lfg_flag lifecycle.
[DataTable(TableName = "lfg_availability")]
public sealed class DbLfgAvailability : DataObject
{
    private DateTime _endTime;
    [DataElement(AllowDbNull = false, Index = true)]
    public string AccountName { get; set; }
    // Empty means any owned character in Realm; never expose AccountName publicly.
    [DataElement(AllowDbNull = false)]
    public string CharacterId { get; set; } = "";
    [DataElement(AllowDbNull = false)]
    public int Realm { get; set; }
    [DataElement(AllowDbNull = false)]
    public int ActivityType { get; set; }
    [DataElement(AllowDbNull = false)]
    public DateTime StartTime { get; set; }
    [DataElement(AllowDbNull = false, Index = true)]
    public DateTime EndTime { get => _endTime; set { _endTime = value; Dirty = true; } }
}

[DataTable(TableName = "lfg_planner_invitation")]
public sealed class DbLfgPlannerInvitation : DataObject
{
    private DateTime _expiresAt;
    [DataElement(AllowDbNull = false, Index = true)]
    public string AvailabilityId { get; set; }
    [DataElement(AllowDbNull = false, Index = true)]
    public string PostingId { get; set; }
    [DataElement(AllowDbNull = false)]
    public string PostingRoleId { get; set; }
    [DataElement(AllowDbNull = false, Index = true)]
    public string RecipientAccount { get; set; }
    [DataElement(AllowDbNull = false, Index = true)]
    public string LeaderAccount { get; set; }
    [DataElement(AllowDbNull = false, Index = true)]
    public DateTime ExpiresAt { get => _expiresAt; set { _expiresAt = value; Dirty = true; } }
}
