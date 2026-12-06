using System.CommandLine;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Tables;

namespace Aspose.Cli.Product.Cells.Commands;

/// <summary><c>cells render</c>: every sheet, or the ones named, each drawn by the engine as one image.</summary>
internal static class RenderCommand
{
    public static CommandDefinition<CellsRenderRequest, CellsRenderResult> Create()
    {
        var sheets = new Option<string[]>(CellsOptionNames.Sheet)
        {
            Description = "A sheet to render, by its name; repeat for several. Default: every sheet of the workbook.",
        }.WithInput(InputKind.None);
        var area = new Option<string?>(CellsOptionNames.Area)
        {
            Description = "An area of the one sheet named, such as A1:G20, set as its print area and drawn alone. Default: the whole sheet.",
        }.WithInput(InputKind.None);
        var dpi = new DpiOption();
        return new(
            "render",
            "Render sheets, or an area of one, to images as the engine draws them.",
            new CommandTraits
            {
                Input = CellsInputs.Workbook,
                Output = OutputTarget.FileOrDirectory(
                    "Output file, for one sheet. Default: the input path with the image extension.",
                    "Directory to create for the images, one per sheet named <stem>.<sheet>.<ext> after the input; it must not exist yet, so do not create it first."),
                UsesFonts = true,
                Target = TargetFormat.Render(CellsFormats.Definitions),
            },
            [sheets, area, .. dpi.Options],
            (parse, standard) =>
            {
                string[] named = parse.GetValue(sheets) ?? [];
                string? drawn = parse.GetValue(area);
                if (drawn is not null && named.Length != 1)
                {
                    standard.Refuse(CliErrors.OptionInvalid(CellsOptionNames.Area, $"an area is of the one sheet --sheet names, and --sheet named {named.Length}"));
                }

                if (drawn is not null && !Key.IsWrittenAs(KeyPart.Area, drawn))
                {
                    standard.Refuse(CliErrors.OptionInvalid(CellsOptionNames.Area, $"'{drawn}' is not an area such as A1:G20"));
                }

                ResolvedOutput output = standard.Output;
                int resolution = standard.Check(() => dpi.Read(parse, output.Format));
                return new CellsRenderRequest
                {
                    Input = standard.Input,
                    Output = output,
                    Directory = standard.Check(() => standard.DirectoryOutputIfGiven),
                    Sheets = named.Length == 0 ? null : named,
                    Area = drawn,
                    Dpi = resolution,
                    Password = standard.InputPassword,
                };
            })
        {
            Examples =
            [
                "cells render book.xlsx --out-dir book-sheets",
                "cells render book.xlsx --sheet Dashboard --area A1:H30 --out dashboard.png",
                "cells render book.xlsx --sheet Data --sheet Summary --out-dir check",
            ],
            Links =
            [
                CommandHelpLink.Schema(CellsModule.Manifest, "render-result", "the fields of the render result"),
            ],
        };
    }
}
