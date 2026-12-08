using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Struo.Api.Hosting;
using Struo.Application.Metadata;
using Struo.Infrastructure.DependencyInjection;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.SampleTemplate;

public sealed class SampleBlogRequiredFieldWarningsTests
{
    [Fact]
    public void The_blog_sample_and_the_core_collections_produce_no_required_field_warning()
    {
        using var sp = new ServiceCollection()
            .AddStruoMetadata(typeof(SampleBlogRequiredFieldWarningsTests).Assembly)
            .BuildServiceProvider();
        var logger = new ListLogger();

        RequiredFieldAdminWarnings.Log(
            sp.GetRequiredService<IMetadataProvider>().GetCollections(),
            sp.GetRequiredService<IEntityRegistry>(),
            sp.GetRequiredService<IM2MDescriptorSource>(),
            logger);

        logger.Entries.Should().BeEmpty();
    }
}
