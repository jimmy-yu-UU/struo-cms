using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using SqlSugar;
using Struo.Api.Hosting;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Infrastructure.Metadata;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Hosting;

// The Password interface only changes the admin input box. Without Hidden the stored value is returned
// in clear text by the REST read endpoints, so each such field is warned about once at startup.
public sealed class PasswordFieldWarningsTests
{
    [CmsCollection("Visible secret", Name = "pfwVisible")]
    public sealed class VisibleSecret
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Interface = FieldInterface.Password)] public string ApiToken { get; set; } = "";
        [CmsField(Interface = FieldInterface.Password)] public string Pin { get; set; } = "";
        [CmsField(Interface = FieldInterface.Password, Hidden = true)] public string Hashed { get; set; } = "";
        [CmsField(Interface = FieldInterface.Text)] public string Title { get; set; } = "";
    }

    private static List<(LogLevel Level, string Message)> Run(params Type[] types)
    {
        var logger = new ListLogger();
        PasswordFieldWarnings.Log(MetadataScanner.ScanTypes(types), logger);
        return [.. logger.Entries];
    }

    [Fact]
    public void Each_visible_Password_field_is_warned_about_once_naming_the_collection_and_the_field()
    {
        var entries = Run(typeof(VisibleSecret));

        entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Warning);
        entries.Should().ContainSingle(e => e.Message.Contains("pfwVisible.apiToken"));
        entries.Should().ContainSingle(e => e.Message.Contains("pfwVisible.pin"));
        entries.Should().OnlyContain(e =>
            e.Message.Contains("clear text") && e.Message.Contains("read permission")
            && e.Message.Contains("Hidden = true") && e.Message.Contains("Nothing hashes"));
    }

    [Fact]
    public void A_hidden_Password_field_and_other_interfaces_are_not_warned_about() =>
        Run(typeof(VisibleSecret)).Should().NotContain(e =>
            e.Message.Contains("hashed") || e.Message.Contains("title"));

    [Fact]
    public void The_shipped_core_collections_produce_no_warning() =>
        Run([.. FrameworkEntityTypes.All]).Should().BeEmpty();
}
