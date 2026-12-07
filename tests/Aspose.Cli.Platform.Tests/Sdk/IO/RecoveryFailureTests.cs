using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

/// <summary>
/// What a rollback report states as a target's <c>failure</c> when putting it back fails, for each
/// kind of failure: one of the system, one the CLI raises itself, a CLI error, a target another
/// process replaced, and a failure of the rollback as a whole. It is an error code or a kebab-case
/// reason, never a .NET type name, and the system's refusal is in the item's <c>os</c>.
/// </summary>
public sealed class RecoveryFailureTests
{
    public static TheoryData<string> PerTargetFailures => ["plain", "system", "denied", "cli"];

    private static Exception PerTarget(string kind) => kind switch
    {
        "plain" => new IOException("rollback fault"),
        "system" => new IOException("rollback fault", unchecked((int)0x80070020)),
        "denied" => new UnauthorizedAccessException("rollback fault"),
        _ => CliErrors.OutputUnwritable(@"C:\target.txt", "rollback fault"),
    };

    [Theory]
    [MemberData(nameof(PerTargetFailures))]
    public void AFailureToPutATargetBack_IsNamedInItsItem(string kind)
    {
        JsonObject item = FirstItem(point => point.Kind == PublicationFaultKind.Rollback && point.EntryIndex == 0 ? PerTarget(kind) : null);

        (string failure, int? os) = kind switch
        {
            "plain" => ("restore-failed", (int?)null),
            "system" => ("OUTPUT_UNWRITABLE", 32),
            "denied" => ("OUTPUT_UNWRITABLE", 5),
            _ => ("OUTPUT_UNWRITABLE", null),
        };
        Assert.Equal(failure, item["failure"]!.GetValue<string>());
        Assert.Equal(os, item["os"]?["error"]?.GetValue<int>());
        Assert.Equal("unknown", item["status"]!.GetValue<string>());
    }

    /// <summary>A target another process replaced after it was published is not put back, and says so.</summary>
    [Fact]
    public void ATargetAnotherProcessReplaced_IsNamedForWhatWasFound()
    {
        string? first = null;
        JsonObject item = FirstItem(point =>
        {
            if (point.Kind == PublicationFaultKind.Publish && point.EntryIndex == 1)
            {
                File.Delete(first!);
                File.WriteAllText(first!, "another process");
                return new IOException("publish fault");
            }
            return null;
        }, path => first = path);

        Assert.Equal("target-replaced", item["failure"]!.GetValue<string>());
        Assert.Null(item["os"]);
    }

    /// <summary>A failure the rollback as a whole raises is every target's failure.</summary>
    [Fact]
    public void AFailureOfTheWholeRollback_IsEveryTargetsFailure()
    {
        CliException error = Commit(point => point.Kind == PublicationFaultKind.Rollback && point.EntryIndex == 0
            ? new InvalidOperationException("rollback broke")
            : null);

        Assert.Equal(ErrorCodes.OutputPublicationPartial, error.Code);
        Assert.All(Assert.IsType<JsonArray>(error.Details!["targets"]), static item =>
            Assert.Equal("rollback-failed", item!["failure"]!.GetValue<string>()));
    }

    private static JsonObject FirstItem(Func<PublicationFaultPoint, Exception?> select, Action<string>? first = null) =>
        Assert.IsType<JsonObject>(Assert.IsType<JsonArray>(Commit(select, first).Details!["targets"])[0]);

    // Publishes two targets, the second of which fails, so the first is put back.
    private static CliException Commit(Func<PublicationFaultPoint, Exception?> select, Action<string>? first = null)
    {
        using var temp = new TempDirectory();
        string one = temp.File("first.txt");
        string two = temp.File("second.txt");
        File.WriteAllText(one, "original-one");
        File.WriteAllText(two, "original-two");
        first?.Invoke(one);
        var faults = new Faults(point =>
            point.Kind == PublicationFaultKind.Publish && point.EntryIndex == 1 && select(point) is { } chosen ? chosen
            : point.Kind == PublicationFaultKind.Publish && point.EntryIndex == 1 ? new IOException("publish fault")
            : select(point));
        using var set = new AtomicOutputSetWriter(TestBudgets.Writer(), temp.Path, faults);
        set.Stage(one, overwrite: true, staged => File.WriteAllText(staged, "replacement-one"));
        set.Stage(two, overwrite: true, staged => File.WriteAllText(staged, "replacement-two"));
        return Assert.Throws<CliException>(() => set.Commit());
    }

    private sealed class Faults(Func<PublicationFaultPoint, Exception?> select) : IPublicationFaultInjector
    {
        public void Hit(PublicationFaultPoint point)
        {
            if (select(point) is { } exception)
            {
                throw exception;
            }
        }
    }
}
