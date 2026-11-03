using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "suspiciousactionburst")]
    public sealed class DbSuspiciousActionBurst : DataObject
    {
        [PrimaryKey(AutoIncrement = true)]
        public long ID { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public DateTime DetectedAt { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string AccountName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterID { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterName { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 32)]
        public string ClientVersion { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false)]
        public double SuspicionScore { get; set; }

        [DataElement(AllowDbNull = false)]
        public int ActionCount { get; set; }

        [DataElement(AllowDbNull = false)]
        public int DurationMs { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public bool UsedClientClock { get; set; }

        [DataElement(AllowDbNull = false, Varchar = 0)]
        public string Signature { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Varchar = 100)]
        public string Reason { get; set; } = string.Empty;

        [DataElement(AllowDbNull = false, Index = true)]
        public int RegionID { get; set; }

        [DataElement(AllowDbNull = false, Index = true)]
        public int ZoneID { get; set; }

        [DataElement(AllowDbNull = false)]
        public int X { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Y { get; set; }

        [DataElement(AllowDbNull = false)]
        public int Z { get; set; }
    }
}
