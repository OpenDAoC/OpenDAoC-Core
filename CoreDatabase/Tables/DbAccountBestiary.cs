using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// An account's discovered monster species, shared by all its characters: one bit per species
    /// (bit DbBestiarySpecies.Id - 1). Created at the account's first login after the bestiary became
    /// account wide, from the union of its characters' old per-character DbCoreCharacter.Bestiary bits.
    /// </summary>
    [DataTable(TableName = "AccountBestiary")]
    public class DbAccountBestiary : DataObject
    {
        private string m_accountName;
        private byte[] m_bits;

        [PrimaryKey]
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string AccountName
        {
            get => m_accountName;
            set { Dirty = true; m_accountName = value; }
        }

        [DataElement(AllowDbNull = true)]
        public byte[] Bits
        {
            get => m_bits;
            set { Dirty = true; m_bits = value; }
        }
    }
}
