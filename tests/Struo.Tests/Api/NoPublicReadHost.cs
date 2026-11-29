using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>A host where no fixture collection and not the <c>file</c> collection is publicly readable.</summary>
public sealed class NoPublicReadApiFactory : NoPublicFileApiFactory
{
    protected override IReadOnlyList<string> PublicReadCollections => [];
}

/// <summary>One <see cref="NoPublicReadApiFactory"/> host for a test class, with the public read grant on <c>file</c> removed.</summary>
public sealed class NoPublicReadFixture : IAsyncLifetime
{
    public NoPublicReadApiFactory Factory { get; } = new();

    public Task InitializeAsync() => Factory.RevokePublicFileReadAsync();

    public Task DisposeAsync()
    {
        Factory.Dispose();
        return Task.CompletedTask;
    }
}
