using DOL.Database.Attributes;

namespace DOL.Database;

[DataTable(TableName = "discord_group_finder_config")]
public class DbDiscordGroupFinderConfig : DataObject
{
    [DataElement(AllowDbNull = false, Unique = true, Varchar = 32)] public string GuildId { get; set; }
    [DataElement(AllowDbNull = false, Varchar = 32)] public string LfgChannelId { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string VoiceCategoryId { get; set; }
    [DataElement(AllowDbNull = true, Varchar = 32)] public string ModeratorRoleId { get; set; }
    [DataElement(AllowDbNull = false)] public int DefaultCapacity { get; set; }
    [DataElement(AllowDbNull = false)] public int ExpiryMinutes { get; set; }
    [DataElement(AllowDbNull = false)] public int DefaultAccentColour { get; set; }
    [DataElement(AllowDbNull = false)] public int AlbionAccentColour { get; set; }
    [DataElement(AllowDbNull = false)] public int MidgardAccentColour { get; set; }
    [DataElement(AllowDbNull = false)] public int HiberniaAccentColour { get; set; }
    [DataElement(AllowDbNull = true)] public string ConfigurationJson { get; set; }
}
