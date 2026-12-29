using System.Text;
using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.Text;

/// <summary>Parses a text encoding name stated on the command line, including .NET code pages.</summary>
public static class TextEncodings
{
    /// <summary>Returns the <see cref="Encoding"/> named by <paramref name="name"/>.</summary>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> when .NET knows no encoding of that name.</exception>
    public static Encoding Parse(string option, string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            throw CliErrors.OptionInvalid(option, $"'{name}' is no encoding name .NET knows, such as utf-8, gb18030 or windows-1252");
        }
    }
}
