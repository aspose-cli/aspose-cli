using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;

namespace Aspose.Cli.Product.Pdf.Engine;

/// <summary>Renders selected PDF pages to images: <c>pdf render</c>.</summary>
internal static class PdfRender
{
    internal static PdfRenderResult Run(PdfSession session, PdfRenderRequest request)
    {
        string filePath = request.Input;
        LicenseState state = session.Outputs.License;
        using LoadedPdf loaded = session.Loader.Open(filePath, request.Password);
        IReadOnlyList<int> pages = RenderSelection.Resolve(request.Pages, loaded.Document.Pages.Count, ErrorCodes.PageNotFound, "page");
        IReadOnlyList<PublishedFile> files = session.Outputs.WriteParts(request.Output, request.Directory, filePath, pages, "page", "--pages",
            (index, path) =>
            {
                using FileStream stream = File.Create(path);
                PdfRaster.RenderPage(
                    session.Budgets,
                    loaded.Document,
                    pages[index],
                    request.Output.Format.Id,
                    request.Dpi,
                    stream);
            });
        return new PdfRenderResult
        {
            Input = FileObjects.Input(filePath, loaded.FormatId, loaded.Protection.Encrypted),
            Outputs = pages.Select((page, index) => new PdfPageOutput(FileObjects.Output(files[index], request.Output.Format, encrypted: false))
            {
                Page = page,
            }).ToArray(),
            Dpi = request.Output.Format.Raster ? request.Dpi : null,
            License = EnvelopeParts.License(state),
        };
    }

}
