using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Reports the staging directories an invocation's publications left
/// (<see cref="ResourceBudgetLedger.RetainedStaging"/>): a result warns of each, an error names
/// the first as its <c>directory</c>.
/// </summary>
public static class RetainedStagingReport
{
    /// <summary>A <c>STAGING_DIRECTORY_RETAINED</c> warning for each directory, in the order they stayed.</summary>
    public static IEnumerable<Warning> Warnings(ResourceBudgetLedger budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        return budgets.RetainedStaging.Select(static directory => new Warning(
            WarningCodes.StagingDirectoryRetained,
            $"A staging directory could not be removed: {directory}"));
    }

    /// <summary>
    /// The error with the first directory as its <c>directory</c>; the error itself when no
    /// directory stayed or it names a directory of its own.
    /// </summary>
    public static CliException Named(CliException error, ResourceBudgetLedger budgets)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(budgets);
        if (budgets.RetainedStaging is not [string directory, ..] || error.Details?["directory"] is not null)
        {
            return error;
        }
        JsonObject details = error.Details?.DeepClone().AsObject() ?? [];
        details["directory"] = directory;
        return CliException.Create(error.Code, error.Message, details, error.InnerException, error.Explanation);
    }
}
