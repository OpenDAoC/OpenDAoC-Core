using DOL.Database;
using DOL.Database.Attributes;
using System;

namespace Core.Database
{
    [DataTable(TableName = "account_assistance_crafting")]
    public class DbAccountAssistanceCrafting : DataObject
    {
        [DataElement(AllowDbNull = false, Index = true)]
        public string HelperAccountId { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public string HelpedAccountId { get; set; }

        [DataElement(AllowDbNull = false)]
        public byte Realm { get; set; }
    }
}
