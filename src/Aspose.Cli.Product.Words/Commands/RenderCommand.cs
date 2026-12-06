using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Product.Words.Commands;

internal static class RenderCommand
{
    public static CommandDefinition<WordsRenderRequest, WordsRenderResult> Create()
    {
        var pages = new PartSelectionOptions("page");
        var dpi = new DpiOption();
        return new(
            "render",
            "Render one or more document pages.",
            new CommandTraits
            {
                Input = WordsInputs.Document,
                Output = OutputTarget.FileOrDirectory(
                    "Output file, for a selection of one page. Default: the input path with the image extension.",
                    "Directory to create for the images, one per selected page named <stem>.<page>.<ext> after the input; it must not exist yet, so do not create it first."),
                UsesFonts = true,
                Target = TargetFormat.Render(WordsFormats.Definitions),
            },
            [.. pages.Options, .. dpi.Options],
            (parse, standard) =>
            {
                PageRange? selection = standard.Check(() => pages.Read(parse));
                ResolvedOutput output = standard.Output;
                int resolution = standard.Check(() => dpi.Read(parse, output.Format));
                return new WordsRenderRequest
                {
                    Input = standard.Input,
                    Output = output,
                    Directory = standard.Check(() => standard.DirectoryOutputIfGiven),
                    Pages = selection,
                    Dpi = resolution,
                    Password = standard.InputPassword,
                };
            })
        {
            Examples =
            [
                "words render contract.docx --pages 1-2 --out-dir review",
                "words render contract.docx --pages 1 --dpi 192 --out review.png",
            ],
            Links =
            [
                CommandHelpLink.Schema(WordsModule.Manifest, "render-result", "the fields of the render result"),
            ],
        };
    }
}
