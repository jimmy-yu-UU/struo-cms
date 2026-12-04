using FluentMigrator;
using Struo.Infrastructure.Migrations;

namespace Struo.Tests.Migrations.Probes.SampleInstall
{
    /// <summary>A migration with the name the blog sample's migration carries, for the install collision check.</summary>
    [Migration(197001010101, "create blog schema elsewhere")]
    public sealed class CreateBlogSchema : StruoMigration
    {
        public override void Up() => Create.Table("probe_sample_install").WithColumn("id").AsInt32().PrimaryKey();
        public override void Down() => Delete.Table("probe_sample_install");
    }
}
