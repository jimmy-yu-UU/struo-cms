using SqlSugar;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;

namespace Struo.Tests.Fixtures;

// Required fields of non-nullable value types (and a Required Guid), next to an optional int and a ReadOnly
// Required int whose class initial value is not the type's default.
[SugarTable("fx_gauges")]
[CmsCollection("Gauge", Icon = "gauge", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class FxGauge : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true, Sort = 1)]
    public string Name { get; set; } = "";

    [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true, Sort = 2)]
    public int Weight { get; set; }

    [CmsField(Label = "Active", Interface = FieldInterface.Boolean, Required = true, Sort = 3)]
    public bool Active { get; set; }

    [CmsField(Label = "Measured", Interface = FieldInterface.DateTime, Required = true, Sort = 4)]
    public DateTime Measured { get; set; }

    [SugarColumn(Length = 18, DecimalDigits = 2)]
    [CmsField(Label = "Price", Interface = FieldInterface.Number, Required = true, Sort = 5)]
    public decimal Price { get; set; }

    [CmsField(Label = "Spare", Interface = FieldInterface.Number, Sort = 6)]
    public int Spare { get; set; }

    [CmsField(Label = "Token", Interface = FieldInterface.Uuid, Required = true, Sort = 7)]
    public Guid Token { get; set; }

    [CmsField(Label = "Edition", Interface = FieldInterface.Number, Required = true, ReadOnly = true, Sort = 8)]
    public int Edition { get; set; } = 1;
}
