using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Extraction;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.Sdk.Licensing;

namespace Aspose.Cli.Sdk.Results;

/// <summary>
/// The SDK write pipeline of one product in one invocation. It resolves the product's license
/// state once and publishes every output the product writes. It is the sole owner of the
/// <c>ENCRYPTION_REMOVED</c> warning: a product tells it whether each document it opened is
/// encrypted (<see cref="InputOpening"/>) and whether each copy it publishes is, and the pipeline
/// compares the two; the command template adds the warning to the result (<see cref="Disclose"/>).
/// A command that publishes nothing, such as a read, discloses nothing.
/// </summary>
public sealed class OutputPipeline : ILicenseState
{
    private readonly ILicenseGate _licenseGate;
    private readonly IEvaluationProfile _profile;
    private readonly object _sync = new();
    private bool _encryptedInput;
    private readonly SortedSet<string> _plainCopies = new(StringComparer.Ordinal);

    /// <summary>Creates the pipeline of one product invocation.</summary>
    /// <param name="licenseGate">The product's license gate, which the pipeline alone applies.</param>
    /// <param name="profile">How the product recognizes its engine's evaluation limits.</param>
    /// <param name="writer">The invocation's atomic file writer.</param>
    public OutputPipeline(ILicenseGate licenseGate, IEvaluationProfile profile, SafeFileWriter writer)
    {
        _licenseGate = licenseGate ?? throw new ArgumentNullException(nameof(licenseGate));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        Writer = writer ?? throw new ArgumentNullException(nameof(writer));
    }

    /// <inheritdoc />
    public LicenseState License => _licenseGate.EnsureApplied();

    /// <summary>
    /// The format declarations of every product of the catalog, by which <see cref="InputOpening"/>
    /// tells an extension that names a format from one no format declares; empty when the
    /// invocation states none, and then only the opening product's declarations count.
    /// </summary>
    public IReadOnlyList<FormatDescriptor> DeclaredFormats { get; init; } = [];

    /// <summary>Whether the engine runs in evaluation mode.</summary>
    public bool IsEvaluation => License == LicenseState.Evaluation;

    private SafeFileWriter Writer { get; }

    /// <summary>
    /// Starts an extraction into the new directory <paramref name="directory"/>, which the guard
    /// creates with its first file. Files the documents embed, copied byte for byte as the
    /// document stores them (<see cref="ExtractionContent.EmbeddedFiles"/>), keep a byte order
    /// mark they start with.
    /// </summary>
    /// <param name="directory">The extraction directory, which does not exist yet.</param>
    /// <param name="content">What the extraction writes.</param>
    /// <param name="byteOrderMark">Whether a derived file keeps the UTF-8 byte order mark its write starts it with (<see cref="ByteOrderMarks"/>).</param>
    public ExtractionGuard BeginExtraction(ResolvedDirectory directory, ExtractionContent content = ExtractionContent.Derived,
        bool byteOrderMark = false)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return new(Writer.ResourceBudgets, directory.Path)
        {
            KeepsByteOrderMark = content == ExtractionContent.EmbeddedFiles || byteOrderMark,
        };
    }

    /// <summary>
    /// Starts a set of files in the new directory <paramref name="directory"/>, which the set
    /// creates with its first file and deletes again unless it commits.
    /// </summary>
    /// <param name="directory">The directory, which does not exist yet.</param>
    public DirectorySet BeginDirectory(ResolvedDirectory directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return new(this, new DirectoryOutput(Writer.ResourceBudgets, directory.Path));
    }

    /// <summary>
    /// Records that the command opened a document whose content its outputs keep: the input it
    /// edits, converts, merges, splits or compares, or a document an operation takes content
    /// from. When one of them is encrypted, every copy the command publishes without encryption
    /// is disclosed as <c>ENCRYPTION_REMOVED</c>.
    /// </summary>
    /// <param name="protection">How the document is protected (<see cref="InputProtection"/>).</param>
    /// <remarks>Only <see cref="InputOpening.Open"/> records it, so no loader can skip it.</remarks>
    internal void Opened(InputProtection protection)
    {
        ArgumentNullException.ThrowIfNull(protection);
        lock (_sync)
        {
            _encryptedInput |= protection.Encrypted;
        }
    }

    /// <summary>
    /// Adds the encryption this invocation removed (<see cref="EncryptionRemoved"/>) to its result,
    /// before the result's own warnings; returns the result unchanged when there is nothing to
    /// disclose or the result carries the warning already.
    /// </summary>
    public ResultEnvelope Disclose(ResultEnvelope result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return EncryptionRemoved() is not { } removed || (result.Warnings ?? []).Any(present => present.Code == removed.Code)
            ? result
            : result with { Warnings = EnvelopeParts.CombineWarnings([removed], result.Warnings) };
    }

    /// <summary>
    /// <c>ENCRYPTION_REMOVED</c> when the command opened an encrypted document and published a
    /// copy of it without encryption; otherwise null.
    /// </summary>
    internal Warning? EncryptionRemoved()
    {
        string[] formats;
        lock (_sync)
        {
            if (!_encryptedInput || _plainCopies.Count == 0)
            {
                return null;
            }

            formats = [.. _plainCopies];
        }

        return new Warning(
            WarningCodes.EncryptionRemoved,
            $"The {string.Join(", ", formats.Select(static format => $"'{format}'"))} output is not encrypted, although an input it was made from is: it opens without a password.");
    }

    /// <summary>
    /// Records a published file: a file in a format that keeps the content of the documents the
    /// command opened is a copy, and an unencrypted copy is disclosed when an opened document
    /// was encrypted. Its declared format alone decides, never how the product rendered it, so
    /// an image is never disclosed; nor is what an extraction writes, which is not recorded here.
    /// </summary>
    internal void RecordCopy(Copy copy)
    {
        if (copy is { Encrypted: false, Image: false } plain)
        {
            lock (_sync)
            {
                _plainCopies.Add(plain.Format);
            }
        }
    }

    /// <summary>
    /// Runs a command handler or a view call of the product, and reports an evaluation limit
    /// the engine raised in it as <c>EVALUATION_LIMIT</c>: in evaluation mode, an engine exception
    /// that the product's evaluation profile recognizes, whether it escaped as it was thrown or
    /// as the <c>ENGINE_ERROR</c> that reports it. This is the one place that translates an
    /// engine's evaluation exception; the error keeps it as its inner exception.
    /// </summary>
    /// <param name="run">The handler or view call.</param>
    internal T ReportingEvaluationLimits<T>(Func<T> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        try
        {
            return run();
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            && EvaluationLimitOf(exception) is { } limit)
        {
            throw limit;
        }
    }

    /// <summary>
    /// The <c>EVALUATION_LIMIT</c> error to report for <paramref name="exception"/>: the limit the
    /// profile recognizes in the engine's exception, which an <c>ENGINE_ERROR</c> holds as its
    /// inner exception, through every <c>ENGINE_ERROR</c> that restates it; or null to let the
    /// exception through unchanged, as any other CLI error.
    /// </summary>
    private CliException? EvaluationLimitOf(Exception exception)
    {
        Exception? thrown = exception;
        while (thrown is CliException error && error.Code == ErrorCodes.EngineError)
        {
            thrown = error.InnerException;
        }

        return thrown is not null and not CliException && _profile.RecognizeLimit(thrown) is { } limit && IsEvaluation
            ? CliErrors.EngineEvaluationLimit(_profile.Engine, limit.Allows, limit.Limit, limit.Unit, thrown)
            : null;
    }

    /// <summary>Publishes one file that <paramref name="write"/> saves.</summary>
    /// <param name="targetPath">The output file.</param>
    /// <param name="format">
    /// The format the file is written in, as the product declares it: an image is never a copy.
    /// The file's extension never decides it, since one format has several (<c>.jpg</c> for jpeg)
    /// and one extension serves several (<c>.txt</c> for csv).
    /// </param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <param name="write">Writes the staged file.</param>
    /// <param name="encrypted">
    /// Whether the written file is encrypted. A file in a document, workbook or presentation
    /// format is a copy of the documents the command opened, and an unencrypted copy of an
    /// encrypted one is disclosed; an image or a data file never is.
    /// </param>
    /// <param name="byteOrderMark">Whether the file keeps the UTF-8 byte order mark <paramref name="write"/> starts it with (<see cref="ByteOrderMarks"/>).</param>
    /// <returns>The facts of the published file.</returns>
    public PublishedFile Write(string targetPath, FormatDescriptor format, bool overwrite, Action<string> write,
        bool encrypted = false, bool byteOrderMark = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        PublishedFile published = Writer.Write(targetPath, overwrite, ByteOrderMarks.Unless(byteOrderMark, write));
        RecordCopy(new Copy(format.Id, format.Image, encrypted));
        return published;
    }

    /// <summary>Publishes a resolved output, one file, and describes it.</summary>
    /// <param name="output">The resolved output.</param>
    /// <param name="encrypted">Whether the written output carries a password.</param>
    /// <param name="write">Writes the staged output.</param>
    public OutputInfo Write(ResolvedOutput output, bool encrypted, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(output);
        PublishedFile written = Write(output.Path, output.Format, output.Overwrite, write, encrypted);
        return FileObjects.Output(written, output.Format, encrypted);
    }

    /// <summary>
    /// Writes an output in a format whose engine writes companion files beside it, such as an
    /// HTML5 deck's scripts, into the new directory <paramref name="directory"/>: the output as
    /// <c>&lt;stem&gt;&lt;ext&gt;</c> after the input, then the files the engine wrote beside it,
    /// each described by its extension.
    /// </summary>
    /// <param name="directory">The new directory, which does not exist yet.</param>
    /// <param name="format">The output's format.</param>
    /// <param name="input">The input document, whose stem names the output.</param>
    /// <param name="encrypted">Whether the written output carries a password.</param>
    /// <param name="write">Writes the output at the path it is given.</param>
    public IReadOnlyList<OutputInfo> WriteWithCompanions(ResolvedDirectory directory, FormatDescriptor format, string input, bool encrypted,
        Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(format);
        string name = PartNames.SafeStem(Path.GetFileNameWithoutExtension(input)) + format.PreferredExtension;
        using DirectorySet set = BeginDirectory(directory);
        IReadOnlyList<PublishedFile> files = set.WriteWithCompanions(name, format, write, encrypted);
        set.Commit();
        // A companion, such as a script of an HTML5 deck, is no document of the output's format.
        return [.. files.Select((file, index) => index == 0 ? FileObjects.Output(file, format, encrypted) : FileObjects.Companion(file))];
    }

    /// <summary>
    /// Starts a set of outputs spanning directories on the same filesystem, published together
    /// when the set commits.
    /// </summary>
    public OutputSet BeginSet(IEnumerable<string> targetDirectories) =>
        new(this, new AtomicOutputSetWriter(Writer, targetDirectories));

    /// <summary>
    /// Writes the images of a render: the one part selected to the <c>--out</c> file of
    /// <paramref name="output"/>, or every part selected into the new directory
    /// <paramref name="directory"/>, each named <c>&lt;stem&gt;.&lt;n&gt;&lt;ext&gt;</c> with the
    /// input's stem and the part's number, padded to the digits of the highest. Without a
    /// directory, a selection of more than one part is refused before anything is written.
    /// </summary>
    /// <param name="output">The resolved output: its format, and the file of one part.</param>
    /// <param name="directory">The new directory, or null when <c>--out-dir</c> was not given.</param>
    /// <param name="input">The input document, whose stem names the files in the directory.</param>
    /// <param name="numbers">The numbers of the parts selected, in order.</param>
    /// <param name="part">What one part is called, such as <c>page</c>.</param>
    /// <param name="option">The selection option, such as <c>--pages</c>.</param>
    /// <param name="write">Writes the image of the part at an index of <paramref name="numbers"/> to a path.</param>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> for several parts without a directory.</exception>
    public IReadOnlyList<PublishedFile> WriteParts(ResolvedOutput output, ResolvedDirectory? directory, string input,
        IReadOnlyList<int> numbers, string part, string option, Action<int, string> write) =>
        WriteParts(output, directory, input, PartNames.Numbered(numbers), part, option, write);

    /// <summary>
    /// Writes the images of a render as <see cref="WriteParts(ResolvedOutput, ResolvedDirectory, string, IReadOnlyList{int}, string, string, Action{int, string})"/>
    /// does, each part in the directory named by its label, such as a sheet's name made safe for
    /// a file name: <c>&lt;stem&gt;.&lt;label&gt;&lt;ext&gt;</c>.
    /// </summary>
    /// <param name="output">The resolved output: its format, and the file of one part.</param>
    /// <param name="directory">The new directory, or null when <c>--out-dir</c> was not given.</param>
    /// <param name="input">The input document, whose stem names the files in the directory.</param>
    /// <param name="labels">The labels of the parts selected, in order, unique as file names.</param>
    /// <param name="part">What one part is called, such as <c>sheet</c>.</param>
    /// <param name="option">The selection option, such as <c>--sheet</c>.</param>
    /// <param name="write">Writes the image of the part at an index of <paramref name="labels"/> to a path.</param>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> for several parts without a directory.</exception>
    public IReadOnlyList<PublishedFile> WriteParts(ResolvedOutput output, ResolvedDirectory? directory, string input,
        IReadOnlyList<string> labels, string part, string option, Action<int, string> write)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(write);
        if (directory is null)
        {
            if (labels.Count != 1)
            {
                throw CliErrors.RenderOfSeveralParts(option, part, labels.Count);
            }

            return [Write(output.Path, output.Format, output.Overwrite, path => write(0, path))];
        }

        string stem = PartNames.SafeStem(Path.GetFileNameWithoutExtension(input));
        using DirectorySet set = BeginDirectory(directory);
        var files = new List<PublishedFile>(labels.Count);
        for (int index = 0; index < labels.Count; index++)
        {
            int current = index;
            files.Add(set.Write($"{stem}.{labels[index]}{output.Format.PreferredExtension}", output.Format, path => write(current, path)));
        }

        set.Commit();
        return files;
    }

    /// <summary>
    /// Publishes an edited document: stages <paramref name="output"/> with the input
    /// precondition, reads the staged file back through <paramref name="verify"/> before
    /// anything is published, and commits. When saving, verifying or
    /// committing fails, nothing is published and the input is left as it was.
    /// </summary>
    /// <typeparam name="TVerification">The product's verification of the staged output.</typeparam>
    /// <param name="output">The resolved output.</param>
    /// <param name="precondition">The input the output replaces, which must not change meanwhile.</param>
    /// <param name="encrypted">Whether the written output carries a password.</param>
    /// <param name="save">Saves the staged file and checks that it opens again.</param>
    /// <param name="verify">Reads the staged file back, or null when the edit is not verified. Issues are reported, not refused.</param>
    /// <param name="byteOrderMark">Whether the output keeps the UTF-8 byte order mark <paramref name="save"/> starts it with (<see cref="ByteOrderMarks"/>).</param>
    /// <param name="beforeCommit">
    /// Runs after the staged file is read back and before it is published, such as closing the
    /// input document so the publication replaces a file no handle of the command holds; null runs nothing.
    /// </param>
    public EditPublication<TVerification> PublishEdit<TVerification>(
        ResolvedOutput output,
        FileWritePrecondition precondition,
        bool encrypted,
        Action<string> save,
        Func<string, TVerification>? verify,
        bool byteOrderMark = false,
        Action? beforeCommit = null)
        where TVerification : class
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(save);
        using OutputSet transaction = BeginSet([output.Directory]);
        StagedOutput staged = transaction.Stage(
            output.Path,
            output.Format,
            output.Overwrite,
            save,
            inputPrecondition: precondition,
            encrypted: encrypted,
            byteOrderMark: byteOrderMark);
        TVerification? verification = verify is null ? null : staged.Read(verify);
        beforeCommit?.Invoke();
        transaction.Commit();
        return new EditPublication<TVerification>(
            FileObjects.Output(staged.Published, output.Format, encrypted), verification);
    }

    /// <summary>A published file: its format id, whether that format is an image, and whether the file is encrypted.</summary>
    internal sealed record Copy(string Format, bool Image, bool Encrypted);
}

/// <summary>
/// A set of outputs staged together and published, refused or rolled back as a whole, through
/// the product's <see cref="OutputPipeline"/>. Disposing a set that did not commit
/// rolls it back.
/// </summary>
public sealed class OutputSet : IDisposable
{
    private readonly OutputPipeline _pipeline;
    private readonly AtomicOutputSetWriter _transaction;
    private readonly List<StagedOutput> _staged = [];
    private readonly List<OutputPipeline.Copy> _copies = [];

    internal OutputSet(OutputPipeline pipeline, AtomicOutputSetWriter transaction)
    {
        _pipeline = pipeline;
        _transaction = transaction;
    }

    /// <summary>Admits a directory and owns only directories this set actually creates.</summary>
    public void EnsureDirectory(string path) => _transaction.EnsureDirectory(path);

    /// <summary>Stages one output that <paramref name="write"/> saves.</summary>
    /// <param name="targetPath">The output file.</param>
    /// <param name="format">The format the output is written in, as the product declares it, never one the file's extension suggests.</param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <param name="write">Writes the staged file.</param>
    /// <param name="inputPrecondition">The input the output replaces, which must not change meanwhile.</param>
    /// <param name="verify">Checks the staged file before it is published.</param>
    /// <param name="encrypted">
    /// Whether the written file is encrypted. A file in a document, workbook or presentation
    /// format is a copy of the documents the command opened, and an unencrypted copy of an
    /// encrypted one is disclosed; an image or a data file never is.
    /// </param>
    /// <param name="byteOrderMark">Whether the output keeps the UTF-8 byte order mark <paramref name="write"/> starts it with (<see cref="ByteOrderMarks"/>).</param>
    public StagedOutput Stage(string targetPath, FormatDescriptor format, bool overwrite, Action<string> write,
        FileWritePrecondition? inputPrecondition = null, Action<string>? verify = null, bool encrypted = false,
        bool byteOrderMark = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        StagedOutput staged = _transaction.Stage(targetPath, overwrite, inputPrecondition, ByteOrderMarks.Unless(byteOrderMark, write), verify);
        _staged.Add(staged);
        _copies.Add(new OutputPipeline.Copy(format.Id, format.Image, encrypted));
        return staged;
    }

    /// <summary>
    /// Publishes every staged output and returns their facts in stage order. A failed commit is
    /// recovered and reported as a stable publication error.
    /// </summary>
    public IReadOnlyList<PublishedFile> Commit()
    {
        _ = _transaction.Commit();
        foreach (OutputPipeline.Copy copy in _copies)
        {
            _pipeline.RecordCopy(copy);
        }

        return [.. _staged.Select(static staged => staged.Published)];
    }

    /// <inheritdoc />
    public void Dispose() => _transaction.Dispose();
}

/// <summary>
/// A set of files written into a new directory through the product's <see cref="OutputPipeline"/>
/// (<see cref="DirectoryOutput"/>). Disposing a set that did not commit deletes what it wrote.
/// </summary>
public sealed class DirectorySet : IDisposable
{
    private readonly OutputPipeline _pipeline;
    private readonly DirectoryOutput _output;
    private readonly List<OutputPipeline.Copy> _copies = [];

    internal DirectorySet(OutputPipeline pipeline, DirectoryOutput output)
    {
        _pipeline = pipeline;
        _output = output;
    }

    /// <summary>Writes one file of the set under a name the command chose.</summary>
    /// <param name="name">A plain file name, unique in the set.</param>
    /// <param name="format">The format the file is written in, as the product declares it, never one the file's extension suggests.</param>
    /// <param name="write">Writes the file.</param>
    /// <param name="encrypted">
    /// Whether the written file is encrypted. A file in a document, workbook or presentation
    /// format is a copy of the documents the command opened, and an unencrypted copy of an
    /// encrypted one is disclosed; an image or a data file never is.
    /// </param>
    /// <param name="byteOrderMark">Whether the file keeps the UTF-8 byte order mark <paramref name="write"/> starts it with (<see cref="ByteOrderMarks"/>).</param>
    public PublishedFile Write(string name, FormatDescriptor format, Action<string> write, bool encrypted = false, bool byteOrderMark = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        PublishedFile file = _output.Write(name, ByteOrderMarks.Unless(byteOrderMark, write));
        _copies.Add(new OutputPipeline.Copy(format.Id, format.Image, encrypted));
        return file;
    }

    /// <summary>
    /// Writes a file whose engine also writes files of its own beside it, and returns every file
    /// of the set, the file first (<see cref="DirectoryOutput.WriteWithCompanions"/>).
    /// </summary>
    /// <param name="name">A plain file name for the file.</param>
    /// <param name="format">The file's format.</param>
    /// <param name="write">Writes the file.</param>
    /// <param name="encrypted">Whether the file is encrypted.</param>
    public IReadOnlyList<PublishedFile> WriteWithCompanions(string name, FormatDescriptor format, Action<string> write, bool encrypted = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        IReadOnlyList<PublishedFile> files = _output.WriteWithCompanions(name, ByteOrderMarks.Unless(declared: false, write));
        _copies.Add(new OutputPipeline.Copy(format.Id, format.Image, encrypted));
        return files;
    }

    /// <summary>Keeps the set and records the copies it wrote.</summary>
    public void Commit()
    {
        _output.Commit();
        foreach (OutputPipeline.Copy copy in _copies)
        {
            _pipeline.RecordCopy(copy);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _output.Dispose();
}

/// <summary>What an extraction writes, which decides whether a file keeps the byte order mark it starts with.</summary>
public enum ExtractionContent
{
    /// <summary>Content the engine derives from the documents, such as text, tables or comments.</summary>
    Derived,

    /// <summary>
    /// Files the documents embed, such as images, media or attachments, copied byte for byte as
    /// the document stores them; the engine writes none of their bytes.
    /// </summary>
    EmbeddedFiles,
}
