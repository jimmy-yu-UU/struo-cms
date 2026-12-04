using SqlSugar;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;

namespace Struo.Tests.Fixtures;

// A ReadOnly Required int that starts at the type's default, so only server code can fill it.
[SugarTable("fx_gauge_stamps")]
[CmsCollection("GaugeStamp", Icon = "stamp", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class FxGaugeStamp : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true, Sort = 1)]
    public string Name { get; set; } = "";

    [CmsField(Label = "Serial", Interface = FieldInterface.Number, Required = true, ReadOnly = true, Sort = 2)]
    public int Serial { get; set; }
}
