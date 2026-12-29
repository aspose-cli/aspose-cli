using System.Text;
using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Product.Words.Contracts;

/// <summary>One <c>words convert</c>.</summary>
public sealed record WordsConvertRequest
{
    /// <summary>The document to convert.</summary>
    public required string Input { get; init; }

    /// <summary>Where the converted document goes, in its format.</summary>
    public required ResolvedOutput Output { get; init; }

    /// <summary>The pages a fixed-page output holds, or null for every page.</summary>
    public PageRange? Pages { get; init; }

    /// <summary>The password that opens the input.</summary>
    public Secret? Password { get; init; }

    /// <summary>The password the output opens with, or null.</summary>
    public Secret? EncryptPassword { get; init; }

    /// <summary>How a txt, md or html input is read, with the options the caller stated; null when none were given.</summary>
    public WordsTextInput? TextInput { get; init; }
}

/// <summary>
/// How a plain text, Markdown or HTML input is read: the options the caller stated. Plain text
/// takes every option; Markdown and HTML take the encoding only.
/// </summary>
/// <param name="Encoding">LoadOptions.Encoding.</param>
/// <param name="AutoNumberingDetection">TxtLoadOptions.AutoNumberingDetection of a txt input.</param>
/// <param name="DetectNumberingWithWhitespaces">TxtLoadOptions.DetectNumberingWithWhitespaces of a txt input.</param>
/// <param name="DetectHyperlinks">TxtLoadOptions.DetectHyperlinks of a txt input.</param>
/// <param name="LeadingSpaces">TxtLoadOptions.LeadingSpacesOptions of a txt input, by its member name.</param>
public sealed record WordsTextInput(
    Encoding? Encoding,
    bool? AutoNumberingDetection = null,
    bool? DetectNumberingWithWhitespaces = null,
    bool? DetectHyperlinks = null,
    string? LeadingSpaces = null);
