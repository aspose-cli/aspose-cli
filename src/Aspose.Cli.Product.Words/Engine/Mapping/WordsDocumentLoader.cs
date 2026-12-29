using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Aspose.Words;
using Aspose.Words.Loading;

namespace Aspose.Cli.Product.Words.Engine.Mapping;

/// <summary>
/// Opens documents as Aspose.Words loads them, under the invocation's budgets, with the engine's
/// warnings passed to the invocation's log and every external resource the engine asks for
/// through its <see cref="IResourceLoadingCallback"/> supplied only from beneath the input's
/// folder (SECURITY.md). The callback stays with the document, so saving, rendering and updating
/// fields ask it too. read, search, edit and render open the formats edit writes; convert opens
/// every format the engine reads, a text format with the options the caller stated and an HTML
/// page with the encoding the caller stated, if any.
/// </summary>
internal sealed class WordsDocumentLoader(InputOpening inputs, OutputPipeline outputs)
{
    /// <summary>
    /// How a document input that does not load is reported: Aspose.Words raises
    /// <see cref="IncorrectPasswordException"/> for a missing or wrong password, a PDF's included;
    /// any other exception it raises while it opens a file is the file's.
    /// </summary>
    internal static readonly InputLoading Loading = new("supported word-processing document", Classify);

    /// <summary>Opens a user input in a format edit writes, with the password its options give.</summary>
    internal LoadedDocument Open(string path, Secret? password, EngineWarningLog warnings) =>
        inputs.Open(outputs, WordsFormats.Definitions, path, () => OpenCore(path, PasswordSource.Option(password), warnings, editable: true, text: null));

    /// <summary>Opens a user input such as a template, with the password <paramref name="password"/> gives.</summary>
    internal LoadedDocument Open(string path, PasswordSource password, EngineWarningLog warnings) =>
        inputs.Open(outputs, WordsFormats.Definitions, path, () => OpenCore(path, password, warnings, editable: true, text: null));

    /// <summary>
    /// Opens a user input in any format the engine reads; a text or HTML format with the options
    /// <paramref name="text"/> states.
    /// </summary>
    internal LoadedDocument OpenAny(string path, Secret? password, WordsTextInput? text, EngineWarningLog warnings) =>
        inputs.OpenForConvert(outputs, WordsFormats.Definitions, path, () => OpenCore(path, PasswordSource.Option(password), warnings, editable: false, text));

    /// <summary>Opens an output this invocation just saved, to read it back; its size is bounded by publication.</summary>
    internal LoadedDocument Reopen(string path, Secret? password, EngineWarningLog warnings) =>
        InputOpening.OpenPublished(() => OpenCore(path, PasswordSource.Option(password), warnings, editable: true, text: null));

    private LoadedDocument OpenCore(string path, PasswordSource password, EngineWarningLog warnings, bool editable, WordsTextInput? text)
    {
        if (text?.LeadingSpaces is { } leadingName)
        {
            _ = ParseLeadingSpaces(leadingName);
        }

        using FileStream input = Loading.Load(path, password, () => InputFiles.OpenRead(path));
        long size = input.Length;
        FileFormatInfo detected = Loading.Load(path, password, () =>
        {
            FileFormatInfo format = FileFormatUtil.DetectFileFormat(input);
            input.Position = 0;
            return format;
        });

        string? id = WordsEngineFormats.IdOf(detected.LoadFormat);
        if (id is null)
        {
            throw Loading.Unreadable(path, "the engine identifies no format of its content it reads");
        }

        // Text the engine detects in a file whose name says another format is not that format.
        bool namedText = WordsFormats.Definitions.NamedBy(path).Any(candidate => candidate.Id == id);
        if (editable && !WordsFormats.IsEditable(id) && (namedText || !WordsFormats.IsText(id)))
        {
            throw CliErrors.FormatUnsupported(Loading.Unreadable(path, $"its content is {id}, which only convert reads"));
        }

        if (WordsFormats.IsText(id) && !namedText)
        {
            throw Loading.Unreadable(path, $"the engine reads its content as {id} text, which convert reads only from a .{id} file with the options for it stated");
        }

        if (detected.IsEncrypted && password.Password is null)
        {
            throw InputLoading.PasswordRefused(path, password);
        }

        var resources = new LocalDocumentResourceLoader(path, inputs.Budgets);
        bool loaded = false;
        try
        {
            // The encoding the caller stated applies to every text or HTML format the engine sniffs.
            LoadOptions options = WordsFormats.IsText(id)
                ? TextOptions(id, text)
                : new LoadOptions { Encoding = WordsFormats.IsHtml(id) ? text?.Encoding : null };
            options.LoadFormat = detected.LoadFormat;
            options.Password = password.Password?.Reveal();
            // A stream carries no name: relative links resolve against the file's folder, as a path load does.
            options.BaseUri = resources.BaseUri;
            options.ResourceLoadingCallback = new LocalResources(resources, markdown: WordsFormats.IsMarkdown(id));
            options.WarningCallback = new WordsWarnings(warnings);
            var document = new Document(input, options);
            // FILENAME fields name the file, as a path load does.
            document.FieldOptions.FileName = path;
            document.WarningCallback = options.WarningCallback;
            resources.ThrowIfFailed();
            inputs.Budgets.EnsureWithin(WordsBudgetDomains.Nodes, document.GetChildNodes(NodeType.Any, true).Count, "items", "post-load");
            loaded = true;
            return new LoadedDocument(document, id, resources, new InputProtection(detected.IsEncrypted), size);
        }
        catch (Exception exception) when (exception is not CliException and not OperationCanceledException)
        {
            resources.ThrowIfFailed();
            throw Loading.Failure(exception, path, password);
        }
        finally
        {
            if (!loaded)
            {
                resources.Dispose();
            }
        }
    }

    /// <summary>The engine's load options of a txt or md input, requiring every option the sniffed format takes.</summary>
    private static LoadOptions TextOptions(string formatId, WordsTextInput? text)
    {
        if (WordsFormats.IsMarkdown(formatId))
        {
            return text?.Encoding is { } encoding
                ? new MarkdownLoadOptions { Encoding = encoding }
                : throw CliErrors.OptionInvalid("--encoding", "a md input is read with it stated: the engine would otherwise detect it");
        }

        var missing = new List<string>(5);
        if (text?.Encoding is null) { missing.Add("--encoding"); }
        if (text?.AutoNumberingDetection is null) { missing.Add("--auto-numbering-detection"); }
        if (text?.DetectNumberingWithWhitespaces is null) { missing.Add("--detect-numbering-with-whitespaces"); }
        if (text?.DetectHyperlinks is null) { missing.Add("--detect-hyperlinks"); }
        if (text?.LeadingSpaces is null) { missing.Add("--leading-spaces"); }
        if (missing.Count > 0)
        {
            string reason = missing.Count == 1
                ? "a txt input is read with it stated: the engine would otherwise detect it"
                : $"a txt input is read with {string.Join(", ", missing)} stated: the engine would otherwise detect them";
            throw CliErrors.OptionInvalid(missing[0], reason);
        }

        return new TxtLoadOptions
        {
            Encoding = text!.Encoding!,
            AutoNumberingDetection = text.AutoNumberingDetection!.Value,
            DetectNumberingWithWhitespaces = text.DetectNumberingWithWhitespaces!.Value,
            DetectHyperlinks = text.DetectHyperlinks!.Value,
            LeadingSpacesOptions = ParseLeadingSpaces(text.LeadingSpaces!),
        };
    }

    /// <summary>Parses a <see cref="TxtLeadingSpacesOptions"/> member name in exact case.</summary>
    internal static TxtLeadingSpacesOptions ParseLeadingSpaces(string leading) =>
        Enum.TryParse(leading, ignoreCase: false, out TxtLeadingSpacesOptions parsed) && Enum.IsDefined(parsed)
        && Enum.GetNames<TxtLeadingSpacesOptions>().Contains(leading, StringComparer.Ordinal)
            ? parsed
            : throw CliErrors.OptionInvalid("--leading-spaces", $"'{leading}' is no member of TxtLeadingSpacesOptions; it is one of: {string.Join(", ", Enum.GetNames<TxtLeadingSpacesOptions>())}");

    private static LoadFailureKind Classify(Exception exception) => exception switch
    {
        IncorrectPasswordException => LoadFailureKind.Password,
        _ => LoadFailureKind.Corrupt,
    };

    /// <summary>Supplies the resources beneath the document's folder through its loader, and no other.</summary>
    private sealed class LocalResources(LocalDocumentResourceLoader resources, bool markdown) : IResourceLoadingCallback
    {
        public ResourceLoadingAction ResourceLoading(ResourceLoadingArgs args)
        {
            // A Markdown or MHTML image's Uri is a path with its escapes decoded
            // (WORDS-RESOURCE-PATH); an HTML page's is an absolute URI. OriginalUri goes along
            // where the engine names a resource by it (WORDS-RESOURCE-EMPTY-URI): in a request
            // with no Uri, as a linked image's or a save's, and in a Markdown image's, which the
            // save asks for again with no Uri and that OriginalUri. An HTML page's save asks by
            // the Uri it gave; its OriginalUri is relative to a base the loader does not see, and
            // a linked image spelled alike is another resource.
            string? original = markdown || string.IsNullOrWhiteSpace(args.Uri) ? args.OriginalUri : null;
            if (resources.TryRead(args.Uri, out byte[] data, image: markdown && args.ResourceType == ResourceType.Image, original: original, asPath: true))
            {
                args.SetData(data);
                return ResourceLoadingAction.UserProvided;
            }

            return ResourceLoadingAction.Skip;
        }
    }
}

/// <summary>Passes each warning the engine reports to the invocation's log, as it reported it.</summary>
internal sealed class WordsWarnings(EngineWarningLog log) : IWarningCallback
{
    public void Warning(WarningInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        log.Add(info.WarningType.ToString(), info.Description);
    }
}

/// <summary>A document Aspose.Words opened, with the resource policy it loads its resources under.</summary>
internal sealed record LoadedDocument(Document Document, string FormatId, LocalDocumentResourceLoader Resources, InputProtection Protection, long SizeBytes) : IOpenedDocument<Document>
{
    /// <inheritdoc />
    public IReadOnlyList<Warning> Warnings => Resources.Warning is { } omitted ? [omitted] : [];

    public void Dispose() => Resources.Dispose();
}
