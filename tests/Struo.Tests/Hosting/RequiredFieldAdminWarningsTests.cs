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

// A Required field the admin form has no input for (a Uuid field that is not a relation key, a Hidden field of
// a non-nullable value type) is warned about once at startup, naming the collection and the field.
public sealed class RequiredFieldAdminWarningsTests
{
    [CmsCollection("Target", Name = "rfaTarget")]
    public sealed class Target
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Interface = FieldInterface.Text)] public string Name { get; set; } = "";
    }

    [CmsCollection("Subject", Name = "rfaSubject")]
    public sealed class Subject
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }

        // Warned about.
        [CmsField(Interface = FieldInterface.Uuid, Required = true)] public Guid Token { get; set; }
        [CmsField(Interface = FieldInterface.Number, Required = true, Hidden = true)] public int Serial { get; set; }

        // Not warned about.
        [CmsField(Interface = FieldInterface.Uuid, Required = true, ReadOnly = true)] public Guid Issued { get; set; } = Guid.NewGuid();
        [CmsField(Interface = FieldInterface.Number, Required = true, Hidden = true, ReadOnly = true)] public int Edition { get; set; } = 1;
        [CmsField(Interface = FieldInterface.Number, Required = true, Hidden = true)] public int? Optional { get; set; }
        [CmsField(Interface = FieldInterface.Text, Required = true, Hidden = true)] public string Note { get; set; } = "";
        [CmsField(Interface = FieldInterface.Number, Required = true)] public int Visible { get; set; }
        [CmsField(Interface = FieldInterface.Uuid)] public Guid Unrequired { get; set; }
        [CmsField(Interface = FieldInterface.Uuid, Required = true)] public Guid TargetId { get; set; }

        [Navigate(NavigateType.ManyToOne, nameof(TargetId))]
        [CmsRelation(Interface = RelationInterface.Dropdown, DisplayTemplate = "{Name}")]
        [SugarColumn(IsIgnore = true)]
        public Target? Target { get; set; }

        [Navigate(typeof(SubjectLabel), nameof(SubjectLabel.SubjectId), nameof(SubjectLabel.LabelId))]
        [CmsRelation(Interface = RelationInterface.TagSelect, DisplayTemplate = "{Name}")]
        [SugarColumn(IsIgnore = true)]
        public List<Target> Labels { get; set; } = [];
    }

    [CmsCollection("Subject label", Name = "rfaSubjectLabel", Hidden = true)]
    public sealed class SubjectLabel
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Interface = FieldInterface.Uuid, Required = true)] public Guid SubjectId { get; set; }
        [CmsField(Interface = FieldInterface.Uuid, Required = true)] public Guid LabelId { get; set; }
    }

    private static List<(LogLevel Level, string Message)> Run(params Type[] types)
    {
        var collections = MetadataScanner.ScanTypes(types);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, MetadataScanner.CollectionTypeMap(types));
        var logger = new ListLogger();

        RequiredFieldAdminWarnings.Log(collections, registry, graph, logger);

        return [.. logger.Entries];
    }

    [Fact]
    public void Each_such_field_is_warned_about_once_naming_the_collection_and_the_field()
    {
        var entries = Run(typeof(Subject), typeof(Target), typeof(SubjectLabel));

        entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Warning);
        entries.Should().ContainSingle(e => e.Message.Contains("rfaSubject.token") && e.Message.Contains("Uuid"));
        entries.Should().ContainSingle(e => e.Message.Contains("rfaSubject.serial") && e.Message.Contains("Hidden"));
        entries.Should().OnlyContain(e =>
            e.Message.Contains("no input") && e.Message.Contains("API client")
            && e.Message.Contains("ReadOnly = true") && !e.Message.Contains("wrong"));
    }

    [Fact]
    public void A_ReadOnly_nullable_string_unrequired_or_visible_field_a_relation_key_and_a_junction_key_are_not_warned_about() =>
        Run(typeof(Subject), typeof(Target), typeof(SubjectLabel)).Should().NotContain(e =>
            e.Message.Contains("issued") || e.Message.Contains("edition") || e.Message.Contains("optional")
            || e.Message.Contains("note") || e.Message.Contains("visible") || e.Message.Contains("unrequired")
            || e.Message.Contains("targetId") || e.Message.Contains("rfaSubjectLabel"));

    [Fact]
    public void The_shipped_core_collections_produce_no_warning() =>
        Run([.. FrameworkEntityTypes.All]).Should().BeEmpty();
}
