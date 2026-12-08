using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using Struo.Domain.Metadata.Enums;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Hosting;

/// <summary>A Password-interface field is write-only over REST whatever its Hidden flag, so declaring one without
/// <c>Hidden = true</c> is not worth a startup warning.</summary>
[Collection("ApiIntegration")]
public sealed class PasswordFieldStartupTests
{
    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get { lock (_messages) return [.. _messages]; }
        }

        public void Emit(LogEvent logEvent)
        {
            lock (_messages) _messages.Add(logEvent.Level + ": " + logEvent.RenderMessage());
        }
    }

    // Production: the Development schema gate runs first and reports a collection whose table does not exist.
    [SqliteOnlyFact("starts a host on a SQLite temp database")]
    public async Task A_Password_field_without_Hidden_starts_the_host_without_a_warning()
    {
        var content = EmittedEntities.Build(
            EmittedEntities.UniqueName("pwstartup"),
            [
                new EmittedEntity("Keyring",
                [
                    new EmittedProperty("Name", typeof(string), FieldInterface.Text),
                    new EmittedProperty("Token", typeof(string), FieldInterface.Password),
                ]),
            ]).GetName().Name!;
        var sink = new CapturingSink();

        await using var host = await ForkHost.StartAsync(
            mutate: s => s["Struo:ContentAssemblies:1"] = content,
            afterAddStruoCms: services => services.AddSingleton<ILogEventSink>(sink),
            environment: "Production");

        sink.Messages.Should().NotBeEmpty("the sink must see the startup log for this test to mean anything");
        sink.Messages.Should().NotContain(m => m.Contains("Password interface") || m.Contains("keyring.token"));
    }
}
