using System;
using DOL.Database.Attributes;

namespace DOL.Database;

[DataTable(TableName = "discord_group_member")]
public class DbDiscordGroupMember : DataObject
{
    [DataElement(AllowDbNull = false, Index = true, Varchar = 64)] public string GroupId { get; set; }
    [DataElement(AllowDbNull = false, Index = true, UniqueColumns = "GroupId", Varchar = 32)] public string DiscordUserId { get; set; }
    [DataElement(AllowDbNull = false, UniqueColumns = "GroupId")] public int SlotNumber { get; set; }
    [DataElement(AllowDbNull = true)] public string BlackthornAccountId { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 64)] public string CharacterId { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 100)] public string CharacterName { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 100)] public string ClassName { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 16)] public string Realm { get; set; }
    [DataElement(AllowDbNull = false)] public int Level { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 16)] public string GroupRole { get; set; }
    [DataElement(AllowDbNull = false)] public bool IsLeader { get; set; }
    [DataElement(AllowDbNull = false)] public DateTime JoinedAt { get; set; }
}
