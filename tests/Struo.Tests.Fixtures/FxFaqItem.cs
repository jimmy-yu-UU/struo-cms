using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;

namespace Struo.Tests.Fixtures;

public sealed class FxFaqItem
{
    [CmsField(Label = "Question", Interface = FieldInterface.Text, Required = true)]
    public string Question { get; set; } = "";

    [CmsField(Label = "Answer", Interface = FieldInterface.Textarea)]
    public string Answer { get; set; } = "";

    [CmsField(Label = "Category", Interface = FieldInterface.Select)]
    [CmsOptions("general:General", "billing:Billing")]
    public string? Category { get; set; }

    [CmsField(Label = "Featured", Interface = FieldInterface.Boolean)]
    public bool? Featured { get; set; }

    [CmsField(Label = "Weight", Interface = FieldInterface.Number)]
    public int? Weight { get; set; }

    [CmsField(Label = "Review Date", Interface = FieldInterface.Date)]
    public DateTime? ReviewedOn { get; set; }
}
