using System.CommandLine;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.IO.Publication;

namespace Aspose.Cli.Sdk.Extensibility.Commanding;

/// <summary>
/// The one <c>--out-dir</c> option of commands that write a set of files into a new directory.
/// It has no alias: <c>--out</c> always names one output file. The directory is never <c>-</c>,
/// nothing may be at its path, and it is never named like a file of a format some command of the
/// tree writes, such as <c>parts.html</c>, which is most likely a file name given where a
/// directory belongs.
/// </summary>
internal sealed class OutputDirectoryOption
{
    private const string Name = StandardOptionNames.OutDir;
    private readonly Option<string?> _directory;

    /// <summary>Creates the option with command-specific help.</summary>
    public OutputDirectoryOption(string description, bool required)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _directory = new Option<string?>(Name)
        {
            Description = description,
            Required = required,
        }.WithInput(InputKind.None);
    }

    /// <summary>Adds the option to one product command.</summary>
    public void AddTo(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Options.Add(_directory);
    }

    /// <summary>
    /// Resolves the directory against the invocation directory, or returns null when the
    /// option was omitted. Nothing may be at its path: the command creates it.
    /// </summary>
    /// <exception cref="CliException">
    /// <c>OPTION_INVALID</c> for <c>-</c> and for a path whose extension is that of a format a
    /// command of the tree writes; <c>OUTPUT_EXISTS</c> when a file or a directory is at the
    /// path; <c>OUTPUT_UNWRITABLE</c> for a path through a link or a device.
    /// </exception>
    public string? Resolve(ParseResult parse, PathResolver paths)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(paths);
        if (parse.GetValue(_directory) is not { } value)
        {
            return null;
        }

        OutputFileOption.RefuseStandardStream(value, Name);
        string path = Path.TrimEndingDirectorySeparator(paths.ResolveOutput(value, Name));
        string trimmed = value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string extension = Path.GetExtension(trimmed);
        if (extension.Length > 1 && !Directory.Exists(path) && !File.Exists(path)
            && Written(parse.RootCommandResult.Command, extension) is { } format)
        {
            throw CliErrors.OptionInvalid(
                Name,
                $"'{value}' names a directory, but {extension} is the extension of {format.Id} files");
        }

        DirectoryOutput.EnsureAbsent(path);
        return path;
    }

    /// <summary>Whether the caller gave the option.</summary>
    public bool IsGiven(ParseResult parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        return parse.GetValue(_directory) is not null;
    }

    /// <summary>Resolves a required directory.</summary>
    public string ResolveRequired(ParseResult parse, PathResolver paths) =>
        Resolve(parse, paths)
            ?? throw CliErrors.OptionInvalid(Name, "is required");

    // The first format, in tree order, that a command of the tree writes through its --to under the extension.
    private static FormatDescriptor? Written(Command root, string extension) =>
        Commands(root)
            .SelectMany(static command => command.Options)
            .Select(StandardOptions.TargetOf)
            .OfType<TargetFormat>()
            .Select(target => target.Offered.DeclaringExtension(extension).FirstOrDefault())
            .FirstOrDefault(static format => format is not null);

    private static IEnumerable<Command> Commands(Command command) =>
        command.Subcommands.SelectMany(Commands).Prepend(command);
}
