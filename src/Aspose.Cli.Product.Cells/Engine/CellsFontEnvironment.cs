using Aspose.Cells;
using Aspose.Cli.Sdk.Rendering;

namespace Aspose.Cli.Product.Cells.Engine;

/// <summary>Aspose.Cells font diagnostics behind the product-neutral <see cref="IFontEnvironment"/>.</summary>
internal sealed class CellsFontEnvironment : IFontEnvironment
{
    /// <inheritdoc />
    /// <remarks>
    /// Font configuration is global to the engine and license-independent, so
    /// this neither opens a workbook nor touches the license gate.
    /// </remarks>
    public EngineFonts ListFonts() => new()
    {
        DefaultFont = FontConfigs.DefaultFontName,
        Sources = FontConfigs.GetFontSources().Select(ToSource).ToArray(),
    };

    /// <inheritdoc />
    /// <remarks>
    /// Adds the profile's directories to the global font configuration for one scope.
    /// The global configuration, not <see cref="LoadOptions.FontConfigs"/>, is used so
    /// individual workbook font configs do not leak into subsequent workbooks.
    /// </remarks>
    public IDisposable UseFonts(FontSearchProfile profile) =>
        FontScope.Enter(profile, static directories =>
        {
            FontSourceBase[] ambient = FontConfigs.GetFontSources();
            FontConfigs.SetFontSources(
            [
                .. ambient,
                .. directories.Select(static directory => new FolderFontSource(directory, false)),
            ]);
            return () => FontConfigs.SetFontSources(ambient);
        });

    private static FontSource ToSource(FontSourceBase source) => source switch
    {
        FolderFontSource folder => new FontSource { Kind = "folder", Location = folder.FolderPath },
        FileFontSource file => new FontSource { Kind = "file", Location = file.FilePath },
        MemoryFontSource => new FontSource { Kind = "memory" },
        _ => new FontSource { Kind = "other" },
    };
}
