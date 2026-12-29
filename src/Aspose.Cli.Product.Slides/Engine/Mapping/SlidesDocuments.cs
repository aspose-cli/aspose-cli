using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;
using Aspose.Slides.Export;
using Aspose.Slides.Warnings;

namespace Aspose.Cli.Product.Slides.Engine.Mapping;

/// <summary>
/// How the object table opens and saves a presentation: the loader's open, and a save in the
/// format the presentation was read in, with the password protection decides. The engine's save
/// of a whole presentation or selected slides, which create and convert use too. Every warning the
/// engine reports through its callback goes to the invocation's log as it was reported.
/// </summary>
internal sealed class SlidesDocuments(SlidesPresentationLoader loader) : ITableDocuments<Presentation>
{
    /// <inheritdoc />
    public DocumentTable<Presentation> Table => SlidesTable.Definition;

    /// <inheritdoc />
    public IReadOnlyList<FormatDescriptor> Formats => SlidesFormats.Editable;

    /// <inheritdoc />
    public IOpenedDocument<Presentation> Open(string path, Secret? password, EngineWarningLog warnings) =>
        loader.OpenTable(path, password, warnings);

    /// <inheritdoc />
    public IOpenedDocument<Presentation> Reopen(string path, Secret? password, EngineWarningLog warnings) =>
        loader.ReopenTable(path, password, warnings);

    /// <inheritdoc />
    public void Save(IOpenedDocument<Presentation> document, string path, string format, OutputProtection protection, EngineWarningLog warnings)
    {
        Presentation presentation = document.Document;
        SlidesOutputProtection.Protect(presentation, protection);
        Save(presentation, path, SlidesEngineFormats.SaveFormatOf(format), slides: null, warnings);
        ((LoadedPresentation)document).Resources.ThrowIfFailed();
    }

    /// <summary>
    /// Saves the presentation, or only the slides <paramref name="slides"/> numbers from 1, in
    /// <paramref name="format"/>, the engine's options set only for its warning callback.
    /// </summary>
    internal static void Save(Presentation presentation, string path, SaveFormat format, IReadOnlyList<int>? slides, EngineWarningLog warnings)
    {
        // The Markdown export makes its image folder under its base path even when it writes no
        // image; a private folder keeps it out of the working directory.
        string? scratch = format == SaveFormat.Md ? UserStorage.CreateTemporaryDirectory("slides-md") : null;
        try
        {
            Save(presentation, path, format, slides, Options(format, warnings, scratch));
        }
        finally
        {
            if (scratch is not null)
            {
                UserStorage.TryDeleteTree(scratch);
            }
        }
    }

    private static void Save(Presentation presentation, string path, SaveFormat format, IReadOnlyList<int>? slides, ISaveOptions? options)
    {
        if (slides is not null && Exports(format))
        {
            if (options is null)
            {
                presentation.Save(path, [.. slides], format);
            }
            else
            {
                presentation.Save(path, [.. slides], format, options);
            }

            return;
        }

        if (slides is not null)
        {
            // A presentation format keeps the selected slides with the deck's size, properties,
            // masters and protection: the others leave this private loaded copy.
            RemoveUnselectedSlides(presentation, slides);
        }

        if (options is null)
        {
            presentation.Save(path, format);
        }
        else
        {
            presentation.Save(path, format, options);
        }
    }

    private static void RemoveUnselectedSlides(Presentation presentation, IReadOnlyList<int> slides)
    {
        var keep = new HashSet<int>(slides);
        ISlide[] unselected = presentation.Slides.Where((_, index) => !keep.Contains(index + 1)).ToArray();
        foreach (ISlide slide in unselected)
        {
            presentation.Slides.Remove(slide);
        }
    }

    /// <summary>
    /// The engine's save options of a format, with nothing set but the warning callback; null for
    /// a format the engine has no options for, which reports no warning. A Markdown export writes
    /// its images under its base path, so it gets a private folder and writes the text alone.
    /// </summary>
    private static ISaveOptions? Options(SaveFormat format, EngineWarningLog warnings, string? basePath)
    {
        ISaveOptions? options = format switch
        {
            SaveFormat.Ppt or SaveFormat.Pps or SaveFormat.Pot => new PptOptions(),
            SaveFormat.Pptx or SaveFormat.Pptm or SaveFormat.Ppsx or SaveFormat.Ppsm or SaveFormat.Potx or SaveFormat.Potm => new PptxOptions(),
            SaveFormat.Pdf => new PdfOptions(),
            SaveFormat.Xps => new XpsOptions(),
            SaveFormat.Html => new HtmlOptions(),
            SaveFormat.Html5 => new Html5Options(),
            SaveFormat.Gif => new GifOptions(),
            SaveFormat.Md => new MarkdownSaveOptions { ExportType = MarkdownExportType.TextOnly, BasePath = basePath },
            _ => null,
        };
        if (options is not null)
        {
            options.WarningCallback = new SlidesWarnings(warnings);
        }

        return options;
    }

    // Whether the format is an export, which the engine saves selected slides of.
    private static bool Exports(SaveFormat format) =>
        format is SaveFormat.Pdf or SaveFormat.Xps or SaveFormat.Html or SaveFormat.Html5 or SaveFormat.Gif or SaveFormat.Md;
}

/// <summary>Passes each warning Aspose.Slides reports to the log, as it reported it, and lets the engine go on.</summary>
internal sealed class SlidesWarnings(EngineWarningLog log) : IWarningCallback
{
    public ReturnAction Warning(IWarningInfo warning)
    {
        log.Add(Enum.GetName(warning.WarningType) ?? warning.WarningType.ToString(), warning.Description);
        return ReturnAction.Continue;
    }
}
