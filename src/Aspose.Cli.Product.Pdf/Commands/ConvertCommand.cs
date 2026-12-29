using System.CommandLine;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Product.Pdf.Commands;

/// <summary>
/// <c>pdf convert</c>: a PDF, or an HTML page, saved in another format with the engine's call for
/// it. --pages applies where the engine's own save selects pages: html and tiff output. A PDF/A
/// output takes --convert-error-action, the parameter of Document.Convert the engine has no default for.
/// </summary>
internal static class ConvertCommand
{
    private const string ErrorAction = "--convert-error-action";

    public static CommandDefinition<PdfConvertRequest, PdfConvertResult> Create()
    {
        var pages = new PartRangeOption("page", "every page", onlyWith: "--to html or tiff", formats: ["html", "tiff"]);
        var action = new Option<string?>(ErrorAction)
        {
            Description = "What Document.Convert does with what the PDF/A profile does not allow, a member name of the engine's ConvertErrorAction, such as Delete or None. Required for a pdfa output.",
        }.WithInput(InputKind.None);
        return new(
            "convert",
            "Convert a PDF, or an HTML page the engine imports, to another format with the engine's call for it. An html output is one file: it holds its images, fonts and styles itself. An md output is a directory, --out-dir: <stem>.md and the images the engine writes beside it.",
            new CommandTraits
            {
                Input = PdfInputs.Document,
                Output = OutputTarget.FileOrDirectory(
                    "Output file; defaults to a sibling using the target extension. md writes --out-dir instead.",
                    "Directory to create for md: <stem>.md and the images the engine writes beside it; it must not exist yet, so do not create it first."),
                UsesFonts = true,
                Target = TargetFormat.Convert("Target format.", PdfFormats.Definitions),
            },
            [.. pages.Options, action],
            (parse, standard) =>
            {
                PageRange? range = standard.Check(() => pages.ReadRange(parse));
                ResolvedOutput output = standard.Output;
                string format = output.Format.Id;
                if (pages.Read(parse) is not null && !pages.AppliesTo(format))
                {
                    standard.Refuse(CliErrors.OptionInvalid(pages.Name, $"a '{format}' output is the whole document; it applies only with --to html or tiff"));
                }

                string? errorAction = parse.GetValue(action);
                bool archive = PdfFormats.IsArchive(format);
                if (archive && errorAction is null)
                {
                    standard.Refuse(CliErrors.OptionInvalid(ErrorAction, $"a '{format}' output is made with Document.Convert, whose ConvertErrorAction has no default"));
                }

                if (!archive && errorAction is not null)
                {
                    standard.Refuse(CliErrors.OptionInvalid(ErrorAction, $"applies only to a pdfa output, not to '{format}'"));
                }

                if (PdfFormats.IsHtmlInput(standard.Input))
                {
                    standard.RefuseInputPassword("an html input carries no password");
                }

                return new PdfConvertRequest
                {
                    Input = standard.Input,
                    Output = output,
                    Directory = standard.Check(() => standard.DirectoryOutputFor(output.Format)),
                    Pages = range,
                    Password = standard.InputPassword,
                    ConvertErrorAction = errorAction,
                };
            })
        {
            Examples =
            [
                "pdf convert report.pdf --out report.docx",
                "pdf convert report.pdf --to pdfa-2b --convert-error-action Delete --out archive.pdf",
                "pdf convert page.html --out page.pdf",
            ],
            Links =
            [
                CommandHelpLink.Schema(PdfModule.Manifest, "convert-result", "the fields of the convert result"),
            ],
        };
    }
}
