using System;
using DOL.Database.Attributes;

namespace DOL.Database;

[DataTable(TableName = "discord_group")]
public class DbDiscordGroup : DataObject
{
    [DataElement(AllowDbNull = false, Unique = true, Varchar = 16)] public string ShortId { get; set; }
    [DataElement(AllowDbNull = false, Index = true, Varchar = 32)] public string GuildId { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 32)] public string SourceChannelId { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string MessageChannelId { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string MessageId { get; set; }
    [DataElement(AllowDbNull = false, Index = true, IndexColumns = "GuildId,Status", Varchar = 32)] public string LeaderDiscordUserId { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 16)] public string Activity { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 100)] public string Destination { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 16)] public string Realm { get; set; }
    [DataElement(AllowDbNull = false)] public int MinimumLevel { get; set; }
    [DataElement(AllowDbNull = false)] public int MaximumLevel { get; set; }
    [DataElement(AllowDbNull = false)] public int Capacity { get; set; }
    [DataElement(AllowDbNull = true)] public string NeededRoles { get; set; }
    [DataElement(AllowDbNull = true)] public string Notes { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 12, Index = true, IndexColumns = "GuildId,CreatedAt")] public string Status { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string VoiceChannelId { get; set; }
    [DataElement(AllowDbNull = false)] public DateTime CreatedAt { get; set; }
    [DataElement(AllowDbNull = false)] public DateTime UpdatedAt { get; set; }
    [DataElement(AllowDbNull = true)] public DateTime StartAt { get; set; }
    [DataElement(AllowDbNull = true)] public DateTime ClosedAt { get; set; }
    [DataElement(AllowDbNull = false, Index = true)] public DateTime ExpiresAt { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string ClosedByDiscordUserId { get; set; }
    [DataElement(AllowDbNull = false)] public int Version { get; set; }
    [DataElement(AllowDbNull = false)] public bool NeedsReconciliation { get; set; }
}
