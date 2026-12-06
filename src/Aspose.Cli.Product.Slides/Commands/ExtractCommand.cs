using System.CommandLine;
using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.Extensibility.Commanding;

namespace Aspose.Cli.Product.Slides.Commands;

internal static class ExtractCommand
{
    public static CommandDefinition<SlidesExtractRequest, SlidesExtractResult> Create()
    {
        var what = new Option<string>("--what") { Required = true, Description = "What to extract: media, the pictures, audio and video the presentation embeds." }.WithInput(InputKind.None);
        what.AcceptOnlyFromAmong([.. SlidesExtractKinds.All]);
        var slides = new PartRangeOption("slide", "every slide");
        return new(
            "extract",
            "Extract the media a presentation embeds, byte for byte.",
            new CommandTraits
            {
                Input = SlidesInputs.Presentation,
                Output = OutputTarget.Directory("Directory to create for the extracted files; nothing is created when nothing is extracted. It must not exist yet, so do not create it first."),
            },
            [what, .. slides.Options],
            (parse, standard) =>
            {
                PageRange? range = standard.Check(() => slides.ReadRange(parse));
                return new SlidesExtractRequest
                {
                    Input = standard.Input,
                    What = parse.GetRequiredValue(what),
                    Output = standard.DirectoryOutput,
                    Slides = range,
                    Password = standard.InputPassword,
                };
            })
        {
            Examples =
            [
                "slides extract deck.pptx --what media --out-dir media",
                "slides extract deck.pptx --what media --slides 2-4 --out-dir media",
            ],
            Links =
            [
                CommandHelpLink.Schema(SlidesModule.Manifest, "extract-result", "the fields of the extract result"),
            ],
        };
    }
}
