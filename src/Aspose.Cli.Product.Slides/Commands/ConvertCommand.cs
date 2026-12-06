using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.Extensibility.Commanding;
using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Product.Slides.Commands;

internal static class ConvertCommand
{
    public static CommandDefinition<SlidesConvertRequest, SlidesConvertResult> Create()
    {
        var slides = new PartRangeOption("slide", "every slide");
        return new(
            "convert",
            "Convert a presentation or selected slides.",
            new CommandTraits
            {
                Input = SlidesInputs.Presentation,
                Output = OutputTarget.FileOrDirectory(
                    "Output file; defaults to a sibling using the target extension. html5 writes --out-dir instead.",
                    "Directory to create for html5: <stem>.html and the scripts and styles the engine writes beside it; it must not exist yet, so do not create it first."),
                Encrypt = SlidesInputs.EncryptedPresentation,
                UsesFonts = true,
                Target = TargetFormat.Convert("Target presentation export format; 'slides render' writes slide images.", SlidesFormats.Definitions),
            },
            [.. slides.Options],
            (parse, standard) =>
            {
                PageRange? range = standard.Check(() => slides.ReadRange(parse));
                ResolvedOutput output = standard.Output;
                Secret? encryptPassword = standard.EncryptPassword();
                return new SlidesConvertRequest
                {
                    Input = standard.Input,
                    Output = output,
                    Directory = standard.Check(() => standard.DirectoryOutputFor(output.Format)),
                    Slides = range,
                    Password = standard.InputPassword,
                    EncryptPassword = encryptPassword,
                };
            })
        {
            Examples =
            [
                "slides convert deck.pptx --out deck.pdf",
                "slides convert deck.pptx --slides 1-3 --out handout.pdf",
                "slides convert deck.pptx --to html5 --out-dir site",
            ],
            Links =
            [
                CommandHelpLink.Schema(SlidesModule.Manifest, "convert-result", "the fields of the convert result"),
            ],
        };
    }
}
