using System;
using DOL.Database.Attributes;

namespace DOL.Database;

[DataTable(TableName = "DirectorIssues")]
public sealed class DbDirectorIssue : DataObject
{
    [DataElement(AllowDbNull = false, Varchar = 32, Index = true)]
    public string DirectorType { get; set; }

    [DataElement(AllowDbNull = true, Varchar = 128, Index = true)]
    public string DirectorId { get; set; }

    [DataElement(AllowDbNull = true, Varchar = 255)]
    public string DirectorName { get; set; }

    [DataElement(AllowDbNull = false)]
    public string SourceFile { get; set; }

    [DataElement(AllowDbNull = true, Varchar = 64, Index = true)]
    public string ReferenceType { get; set; }

    [DataElement(AllowDbNull = true, Varchar = 255)]
    public string ReferenceValue { get; set; }

    [DataElement(AllowDbNull = false)]
    public string FailureReason { get; set; }

    [DataElement(AllowDbNull = false, Index = true)]
    public DateTime DetectedAt { get; set; }
}
