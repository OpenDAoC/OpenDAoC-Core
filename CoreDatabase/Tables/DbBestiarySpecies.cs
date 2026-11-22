using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "BestiarySpecies")]
    public class DbBestiarySpecies : DataObject
    {
        // Permanent, one-based bit positions. Never recycle or renumber these IDs.
        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Unique = true, Varchar = 255)]
        public string Name { get; set; }
    }
}
