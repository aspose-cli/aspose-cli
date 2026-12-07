using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>The errors of output publication, which report its snapshots and rollback.</summary>
internal static class PublicationErrors
{
    /// <summary>
    /// A target that is no longer the file the command read before it was replaced, with what
    /// differs (<see cref="FileVersion.Change"/>).
    /// </summary>
    internal static CliException OutputConflict(
        string path,
        FileVersion expected,
        FileVersion actual,
        string change) => CliException.Create(
        ErrorCodes.OutputConflict,
        $"Output changed while the operation was preparing to publish it: {path} ({change})",
        details: new JsonObject
        {
            ["path"] = path,
            ["expectedExists"] = expected.Exists,
            ["expectedSizeBytes"] = expected.Exists ? expected.Length : null,
            ["actualExists"] = actual.Exists,
            ["actualSizeBytes"] = actual.Exists ? actual.Length : null,
        },
        explanation: change);

    internal static CliException OutputPublicationFailure(
        Exception commitFailure,
        PublicationRecoveryReport recovery)
    {
        ArgumentNullException.ThrowIfNull(commitFailure);
        ArgumentNullException.ThrowIfNull(recovery);
        var items = new JsonArray();
        foreach (PublicationRecoveryItem item in recovery.Items)
        {
            var state = new JsonObject
            {
                ["target"] = item.Target,
                ["originalExisted"] = item.OriginalExisted,
                ["published"] = item.Published,
                ["status"] = item.Status,
                ["metadataVerified"] = item.MetadataVerified,
                ["failure"] = item.Failure,
            };
            if (item.Os is { } os)
            {
                state["os"] = new JsonObject { ["error"] = os.Error, ["message"] = os.Message };
            }
            state["originalPath"] = item.OriginalPath;
            items.Add(state);
        }

        string originalCode = commitFailure is CliException cli
            ? cli.Code.Name
            : ErrorCodes.OutputUnwritable.Name;
        var details = new JsonObject
        {
            ["originalError"] = new JsonObject
            {
                ["code"] = originalCode,
                ["details"] = commitFailure is CliException source && source.Details is not null
                    ? source.Details.DeepClone()
                    : null,
            },
            ["recoveryComplete"] = recovery.RecoveryComplete,
            ["targets"] = items,
        };
        if (recovery.RecoveryComplete
            && commitFailure is CliException original)
        {
            JsonObject originalDetails = original.Details?.DeepClone().AsObject() ?? [];
            originalDetails["recoveryComplete"] = true;
            originalDetails["targets"] = items.DeepClone();
            return CliException.Create(
                original.Code,
                original.Message,
                details: originalDetails,
                innerException: original);
        }

        return CliException.Create(
            recovery.RecoveryComplete
                ? ErrorCodes.OutputPublicationFailed
                : ErrorCodes.OutputPublicationPartial,
            recovery.RecoveryComplete
                ? "The output set could not be published; every target was restored."
                : "The output set could not be published and recovery left one or more targets in an unknown or mixed state.",
            details: details,
            innerException: commitFailure);
    }
}
