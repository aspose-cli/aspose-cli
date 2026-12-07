using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Single-file convenience entry point over the shared output transaction.</summary>
public sealed class SafeFileWriter
{
    private readonly ResourceBudgetLedger _resourceBudgets;

    public SafeFileWriter(ResourceBudgetLedger resourceBudgets) =>
        _resourceBudgets = resourceBudgets ?? throw new ArgumentNullException(nameof(resourceBudgets));

    internal ResourceBudgetLedger ResourceBudgets => _resourceBudgets;

    /// <summary>Publishes one file atomically and returns its facts.</summary>
    public PublishedFile Write(string targetPath, bool overwrite, Action<string> writeToTemp) =>
        Write(targetPath, overwrite, inputPrecondition: null, writeToTemp).Published;

    public SafeWriteResult Write(string targetPath, bool overwrite,
        FileWritePrecondition? inputPrecondition, Action<string> writeToTemp)
    {
        string target = OutputPathValidator.NormalizeFile(targetPath);
        using var transaction = new AtomicOutputSetWriter(this, [System.IO.Path.GetDirectoryName(target)!]);
        StagedOutput staged;
        try
        {
            staged = transaction.Stage(target, overwrite, inputPrecondition, writeToTemp);
        }
        catch (Exception exception) when (IsOwnFileFailure(exception))
        {
            throw SystemRefusals.Of(FileStep.WriteOutput, target, exception, "the staged output could not be written", "write");
        }
        transaction.Commit();
        return new SafeWriteResult(staged.SizeBytes)
        {
            Published = staged.Published,
        };
    }

    // A file failure the engine raised while it wrote is the engine's (ExceptionOrigin), which
    // passes as it was thrown, as it does from every other command.
    internal static bool IsOwnFileFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException && !ExceptionOrigin.FromEngine(exception);

    internal void ConsumeOutput(long bytes, string phase) =>
        _resourceBudgets.Consume(ResourceBudgetKinds.OutputBytes, bytes, "bytes", phase);
}

/// <summary>Outcome of one atomic file write.</summary>
public sealed record SafeWriteResult(long SizeBytes)
{
    /// <summary>The facts of the published file.</summary>
    public PublishedFile Published { get; init; } = null!;
}
