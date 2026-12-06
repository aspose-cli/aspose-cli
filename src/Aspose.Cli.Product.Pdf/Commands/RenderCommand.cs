using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Product.Pdf.Commands;

internal static class RenderCommand
{
    public static CommandDefinition<PdfRenderRequest, PdfRenderResult> Create()
    {
        var pages = new PartSelectionOptions("page");
        var dpi = new DpiOption();
        return new(
            "render",
            "Render one or more PDF pages.",
            new CommandTraits
            {
                Input = PdfInputs.Document,
                Output = OutputTarget.FileOrDirectory(
                    "Output file, for a selection of one page. Default: the input path with the image extension.",
                    "Directory to create for the images, one per selected page named <stem>.<page>.<ext> after the input; it must not exist yet, so do not create it first."),
                UsesFonts = true,
                Target = TargetFormat.Render(PdfFormats.Definitions),
            },
            [.. pages.Options, .. dpi.Options],
            (parse, standard) =>
            {
                PageRange? selection = standard.Check(() => pages.Read(parse));
                ResolvedOutput output = standard.Output;
                int resolution = standard.Check(() => dpi.Read(parse, output.Format));
                return new PdfRenderRequest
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
                "pdf render report.pdf --pages 1-2 --out-dir pages",
                "pdf render report.pdf --to svg --pages 3 --out page.svg",
            ],
            Links =
            [
                CommandHelpLink.Schema(PdfModule.Manifest, "render-result", "the fields of the render result"),
            ],
        };
    }
}
