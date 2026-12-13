using Aspose.Cells;
using Aspose.Cli.Sdk.Licensing;

namespace Aspose.Cli.Product.Cells.Engine.Mapping;

/// <summary>
/// Names the engine whose evaluation mode the SDK discloses. It recognizes no mark: a run
/// without a license is stated once, as the result's license mode, and the evaluation warning
/// sheets the engine adds stay in the workbook and in what a read returns, as the engine made them.
/// It recognizes the engine's one evaluation limit, which the SDK reports as <c>EVALUATION_LIMIT</c>.
/// </summary>
internal sealed class CellsEvaluationProfile : IEvaluationProfile
{
    // How many files Aspose.Cells evaluation mode opens in one process before it refuses more.
    private const int OpenLimit = 100;

    // The engine's message on the CellsException, of the code License, that refuses the next file.
    private const string OpenLimitMessage = "have opened files exceeding limitation";

    public string Engine => "Aspose.Cells";

    /// <summary>
    /// Evaluation mode refuses to open a file once its process has opened <see cref="OpenLimit"/>,
    /// which only a long-lived process reaches.
    /// </summary>
    public EvaluationLimitFact? RecognizeLimit(Exception exception) => IsOpenLimit(exception)
        ? new EvaluationLimitFact($"opens at most {OpenLimit} files in one process", OpenLimit, "files")
        : null;

    /// <summary>
    /// Whether <paramref name="exception"/> is evaluation mode refusing to open another file, as the
    /// engine's message says; any other exception of the code License is the engine's, as it says it.
    /// </summary>
    internal static bool IsOpenLimit(Exception exception) =>
        exception is CellsException { Code: ExceptionType.License } refusal && refusal.Message.Contains(OpenLimitMessage, StringComparison.Ordinal);
}
