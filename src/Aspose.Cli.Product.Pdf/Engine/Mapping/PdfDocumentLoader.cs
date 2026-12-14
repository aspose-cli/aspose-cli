using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Aspose.Pdf;
using Aspose.Pdf.Facades;

namespace Aspose.Cli.Product.Pdf.Engine.Mapping;

internal sealed class PdfDocumentLoader
{
    private readonly ResourceBudgetLedger _resourceBudgets;
    private readonly OutputPipeline _outputs;

    /// <param name="resourceBudgets">The invocation's resource budgets.</param>
    /// <param name="outputs">The write pipeline, which learns whether each opened input is encrypted.</param>
    internal PdfDocumentLoader(ResourceBudgetLedger resourceBudgets, OutputPipeline outputs)
    {
        _resourceBudgets = resourceBudgets ?? throw new ArgumentNullException(nameof(resourceBudgets));
        _outputs = outputs ?? throw new ArgumentNullException(nameof(outputs));
    }

    /// <summary>
    /// How a PDF input that does not load is reported: Aspose.PDF raises
    /// <see cref="InvalidPasswordException"/> for a missing or wrong password, and any other
    /// exception of its own for bytes it cannot read.
    /// </summary>
    internal static readonly InputLoading Loading = new(
        "PDF document",
        static exception => exception switch
        {
            InvalidPasswordException => LoadFailureKind.Password,
            _ when exception.GetType().Assembly.GetName().Name == "Aspose.PDF" => LoadFailureKind.Corrupt,
            _ => LoadFailureKind.Other,
        });

    public LoadedPdf Open(string path, PasswordSource password) =>
        InputOpening.Open(_outputs, _resourceBudgets, PdfFormats.Definitions, path, () => OpenCore(path, password));

    /// <summary>Opens a user input with the password from the command's <c>--password-env</c>, if any.</summary>
    public LoadedPdf Open(string path, Secret? password) => Open(path, PasswordSource.Option(password));

    /// <summary>Opens the document a convert reads, with the password from its <c>--password-env</c>, if any.</summary>
    internal LoadedPdf OpenForConvert(string path, Secret? password) =>
        InputOpening.OpenForConvert(_outputs, _resourceBudgets, PdfFormats.Definitions, path, () => OpenCore(path, PasswordSource.Option(password)));

    // Generated candidates are bounded by publication, not a second user-input admission.
    internal LoadedPdf OpenPublishedCandidate(string path, Secret? password) =>
        InputOpening.OpenPublished(() => OpenCore(path, PasswordSource.Option(password)));

    /// <summary>
    /// Imports an HTML page: new Document(stream, new HtmlLoadOptions(folder) { CustomLoaderOfExternalResources }),
    /// the engine's default page size and margins.
    /// </summary>
    internal LoadedPdf OpenHtml(string path, HtmlImportResources resources) =>
        InputOpening.OpenForConvert(_outputs, _resourceBudgets, PdfFormats.Definitions, path, () =>
        {
            FileStream? stream = null;
            try
            {
                stream = InputFiles.OpenRead(path);
                // The HTML import closes the stream it reads, so its length is taken first.
                long size = stream.Length;
                Document document = Admitted(
                    new Document(stream, new HtmlLoadOptions(resources.BaseDirectory) { CustomLoaderOfExternalResources = resources.Load }),
                    resources.ThrowIfFailed);
                var loaded = new LoadedPdf(document, false, stream, size);
                stream = null;
                return loaded;
            }
            catch (Exception exception) when (exception is not CliException and not OperationCanceledException)
            {
                // An import that throws has failed inside the engine: the page is no PDF that could
                // be corrupt. The references the loader supplied nothing for are listed as they are.
                resources.ThrowIfFailed();
                if (resources.NotSupplied() is { } details)
                {
                    throw EngineErrors.EngineFailed("PDF", exception, details);
                }

                throw;
            }
            finally
            {
                stream?.Dispose();
            }
        });

    private LoadedPdf OpenCore(string path, PasswordSource password)
    {
        FileStream? stream = null;
        try
        {
            // The engine reads the document from the stream as it needs it, so the stream
            // stays open for the document's lifetime.
            stream = InputFiles.OpenRead(path);
            long size = stream.Length;
            Document document = Admitted(password.Password is null
                ? new Document(stream)
                : new Document(stream, password.Password.Reveal()));
            var loaded = new LoadedPdf(document, new PdfFileInfo(document).HasOpenPassword, stream, size);
            stream = null;
            return loaded;
        }
        catch (Exception exception) when (exception is not CliException and not OperationCanceledException)
        {
            throw Loading.Failure(exception, path, password);
        }
        finally
        {
            stream?.Dispose();
        }
    }

    /// <summary>
    /// A document the engine just loaded, once <paramref name="check"/> passes and its pages and
    /// annotations are within their post-load budgets; otherwise it is disposed and the error
    /// passes on.
    /// </summary>
    private Document Admitted(Document document, Action? check = null)
    {
        try
        {
            check?.Invoke();
            _resourceBudgets.EnsureWithin(
                PdfBudgetDomains.Pages,
                document.Pages.Count,
                "items",
                "post-load");
            // Annotations are the per-page objects a loaded PDF exposes; Paragraphs
            // belongs to the generator model and is always empty after a load.
            long objects = PdfTable.Each(document.Pages)
                .Sum(static page => (long)page.Annotations.Count);
            _resourceBudgets.EnsureWithin(
                PdfBudgetDomains.Objects,
                objects,
                "items",
                phase: "post-load");
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }
}

/// <summary>A loaded document and the input stream it reads from, disposed together.</summary>
/// <param name="Document">The loaded document.</param>
/// <param name="HasOpenPassword">
/// Whether opening the file requires a user password; false for a file with only an owner
/// password, which the engine opens with its empty user password.
/// </param>
/// <param name="Source">The input stream the document reads from.</param>
/// <param name="SizeBytes">The length of that stream when it was opened, before the engine read it.</param>
internal sealed record LoadedPdf(Document Document, bool HasOpenPassword, Stream Source, long SizeBytes)
    : IOpenedDocument<Document>
{
    /// <inheritdoc />
    public string FormatId => "pdf";

    /// <inheritdoc />
    public IReadOnlyList<Warning> Warnings => [];

    /// <summary>Whether the file is encrypted, as it was opened; a later decryption does not change it.</summary>
    public bool Encrypted { get; } = Document.IsEncrypted;

    /// <inheritdoc />
    public InputProtection Protection => new(Encrypted, HasOpenPassword);

    public void Dispose()
    {
        Document.Dispose();
        Source.Dispose();
    }
}
