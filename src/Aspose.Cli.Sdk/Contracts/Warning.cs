using System.Text.Json.Serialization;

namespace Aspose.Cli.Sdk.Contracts;

/// <summary>
/// A non-fatal condition of a command that succeeded. Warnings are part of the public contract.
/// </summary>
[SchemaId("warning")]
public sealed record Warning
{
    /// <summary>Creates a warning with a declared code.</summary>
    /// <param name="code">The declared code.</param>
    /// <param name="message">Human-readable statement of the condition.</param>
    public Warning(WarningCode code, string message)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        Code = code;
        Message = message;
    }

    /// <summary>Stable SCREAMING_SNAKE_CASE identifier, e.g. <c>ENCRYPTION_REMOVED</c>.</summary>
    [Pattern("^[A-Z][A-Z0-9_]*$")]
    public WarningCode Code { get; }

    /// <summary>Human-readable statement of the condition.</summary>
    [MinLength(1)]
    public string Message { get; init; }

    /// <summary>
    /// The affected item's address, as <c>read</c> and <c>edit</c> write it, such as <c>page/3</c>,
    /// <c>slide/256/shape/4</c> or <c>sheet/Sheet1/cell/A1</c>; omitted when the condition concerns no
    /// single item, such as the whole document.
    /// </summary>
    [MinLength(1)]
    public string? Location { get; init; }

    /// <summary>Whether this condition leaves the output incomplete, or different from the input.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AffectsCompleteness { get; init; }
}

/// <summary>The warning codes the SDK's shared mechanisms emit.</summary>
public static class WarningCodes
{
    /// <summary>A document referenced remote resources, which the CLI did not load.</summary>
    public static readonly WarningCode RemoteResourcesBlocked = new("REMOTE_RESOURCES_BLOCKED");

    /// <summary>The input was encrypted and the output is not: its format cannot hold the encryption.</summary>
    public static readonly WarningCode EncryptionRemoved = new("ENCRYPTION_REMOVED");

    /// <summary>A publication's staging directory, named in the message, could not be removed and is still there.</summary>
    public static readonly WarningCode StagingDirectoryRetained = new("STAGING_DIRECTORY_RETAINED");

    /// <summary>Every common warning code in this SDK build.</summary>
    public static IReadOnlyList<WarningCode> All { get; } =
    [
        RemoteResourcesBlocked,
        EncryptionRemoved,
        StagingDirectoryRetained,
    ];
}
