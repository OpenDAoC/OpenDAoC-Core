using DOL.Database.Attributes;

namespace DOL.Database;

/// <summary>
/// Optional database-backed replacement content for a Quest or NPC Director XML file.
/// The key is the director file path; Contents contains the complete XML document.
/// </summary>
[DataTable(TableName = "directoroverload")]
public sealed class DbDirectorOverload : DataObject
{
    [PrimaryKey]
    [DataElement(AllowDbNull = false, Varchar = 255)]
    public string Key { get; set; }

    [DataElement(AllowDbNull = false)]
    public string Contents { get; set; }
}
