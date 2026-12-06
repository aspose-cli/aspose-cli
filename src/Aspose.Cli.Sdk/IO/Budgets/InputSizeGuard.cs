using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.IO.Budgets;

/// <summary>
/// Bounds the size of an input document the engine will load into memory. A
/// pathologically large file fails fast with a clear, actionable error instead of
/// exhausting memory. The invocation ledger's <see cref="ResourceBudgetKinds.InputBytes"/>
/// limit is the only source of the budget; the host sets it from
/// <c>--max-input-bytes</c> or <see cref="BudgetVariable"/>.
/// </summary>
public static class InputSizeGuard
{
    /// <summary>Environment variable the host reads for the default byte budget, named after <c>--max-input-bytes</c>.</summary>
    public const string BudgetVariable = DistributionInfo.EnvironmentVariablePrefix + "MAX_INPUT_BYTES";

    /// <summary>Default budget: 1 GiB.</summary>
    public const long DefaultMaxBytes = ResourceBudgetDefaults.DefaultInputBytes;

    /// <summary>Hard safety maximum: 4 GiB.</summary>
    public const long MaximumBytes = ResourceBudgetDefaults.MaximumInputBytes;

    /// <summary>
    /// Resolves the host's byte budget from <paramref name="readEnvironment"/>, falling
    /// back to <see cref="DefaultMaxBytes"/> when unset or not a valid positive integer.
    /// </summary>
    public static long ResolveMaxBytes(Func<string, string?> readEnvironment)
    {
        ArgumentNullException.ThrowIfNull(readEnvironment);
        string? raw = readEnvironment(BudgetVariable);
        return long.TryParse(raw, out long value)
            && value > 0
            && value <= MaximumBytes
            ? value
            : DefaultMaxBytes;
    }

    /// <summary>
    /// Admits the file at <paramref name="path"/> against the ledger's input-byte limit,
    /// or verifies that an already admitted file has not changed since.
    /// </summary>
    /// <exception cref="CliException">
    /// <c>FILE_TOO_LARGE</c> above the limit; <c>INPUT_CHANGED</c> after admission.
    /// </exception>
    public static void Ensure(ResourceBudgetLedger resourceBudgets, string path)
    {
        ArgumentNullException.ThrowIfNull(resourceBudgets);
        ArgumentException.ThrowIfNullOrEmpty(path);
        resourceBudgets.VerifyAdmission(path);
    }

    /// <summary>
    /// The file at <paramref name="path"/>, which the system says exists and is no folder. Its
    /// attributes are read with <see cref="File.GetAttributes(string)"/>, the one call that
    /// reports the system's refusal with its error (a <see cref="FileInfo"/> reads a missing file
    /// as attributes of -1), so the refusal is the error <see cref="SystemRefusals"/> names for
    /// reading an input; a folder, or a file gone before its size is read, is not found.
    /// </summary>
    internal static FileInfo ReadInfo(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception exception) when (SystemRefusals.IsRefusal(exception))
        {
            throw SystemRefusals.Of(FileStep.ReadInput, path, exception);
        }
        var info = new FileInfo(path);
        return (attributes & FileAttributes.Directory) == 0 && info.Exists ? info : throw CliErrors.FileNotFound(path);
    }
}
