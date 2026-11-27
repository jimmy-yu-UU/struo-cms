using AwesomeAssertions;
using Struo.Application.Query;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Api;

public sealed class WriteResponseTests
{
    private sealed class Permissions(bool canRead) : IPermissionService
    {
        public bool CanRead(string collection) => canRead;
        public bool CanWrite(string collection) => true;
        public bool CanDelete(string collection) => true;
        public IReadOnlyCollection<string> ReadableFields(string collection, IEnumerable<string> allFieldNames) =>
            allFieldNames.ToArray();
    }

    private static readonly Dictionary<string, object?> Written = new()
    {
        ["id"] = "a", ["version"] = 3L, ["status"] = "published", ["tags"] = new[] { "t" },
    };

    [Fact]
    public void A_caller_who_can_read_gets_the_item_as_written()
    {
        var shaped = WriteResponse.ForCaller(new Permissions(canRead: true), "c", Written);

        shaped.Should().BeSameAs(Written);
    }

    [Fact]
    public void A_caller_who_cannot_read_gets_the_id_and_the_version()
    {
        var shaped = WriteResponse.ForCaller(new Permissions(canRead: false), "c", Written);

        shaped.Should().Equal(new Dictionary<string, object?> { ["id"] = "a", ["version"] = 3L });
        Written.Should().HaveCount(4, "the written item is not changed");
    }

    [Fact]
    public void An_item_without_a_version_gets_only_the_id()
    {
        var unversioned = new Dictionary<string, object?> { ["id"] = "a", ["name"] = "n" };

        var shaped = WriteResponse.ForCaller(new Permissions(canRead: false), "c", unversioned);

        shaped.Should().Equal(new Dictionary<string, object?> { ["id"] = "a" });
    }
}
