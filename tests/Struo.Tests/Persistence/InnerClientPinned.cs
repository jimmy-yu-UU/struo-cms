using SqlSugar;

namespace Struo.Tests.Persistence;

/// <summary>
/// A SqlSugarScope creates its inner client on first use and keeps it for the async flow that created it.
/// Touching the client from the synchronous part of a test method fixes one inner client for every later
/// await of that test, so a hook set on the scope and the commands that follow reach the same inner client.
/// </summary>
internal static class InnerClientPinned
{
    public static ISqlSugarClient To(ISqlSugarClient scope)
    {
        _ = scope.Ado.CommandTimeOut;
        return scope;
    }
}
