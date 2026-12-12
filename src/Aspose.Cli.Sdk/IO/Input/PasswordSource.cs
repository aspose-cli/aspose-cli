using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.IO.Input;

/// <summary>
/// The password an input is opened with: one a command option or an operation field supplies, or
/// none at all, for a file the command opens without a password, such as a template. The loader
/// that opens the input passes it to <see cref="InputLoading"/>, which builds the password error,
/// so no caller restates it. The default is an option without a password.
/// </summary>
public readonly struct PasswordSource
{
    private readonly bool _none;
    private readonly string? _input;

    private PasswordSource(Secret? password, bool none, string? input = null)
    {
        Password = password;
        _none = none;
        _input = input;
    }

    /// <summary>The password the input is opened with, if any.</summary>
    public Secret? Password { get; }

    /// <summary>A password a command option or an operation field supplies.</summary>
    /// <param name="password">The password, if the option or field was given.</param>
    public static PasswordSource Option(Secret? password) => new(password, none: false);

    /// <summary>
    /// The password option of one of the two documents a command reads, whose error names that
    /// document's argument: only the open that uses it knows which of the two it is, as both may
    /// be one file.
    /// </summary>
    /// <param name="password">The password, if the option was given.</param>
    /// <param name="input">The argument that names the document, such as <c>right</c>.</param>
    internal static PasswordSource OfInput(Secret? password, string input) => new(password, none: false, input);

    /// <summary>No password: the command opens the input without one, such as a template.</summary>
    public static PasswordSource None() => new(password: null, none: true);

    /// <summary>
    /// The error for an encrypted <paramref name="path"/> this password does not open:
    /// <c>PASSWORD_REQUIRED</c> without a password, <c>PASSWORD_INVALID</c> with one; for one of
    /// two documents, naming its argument in <c>details.argument</c>.
    /// </summary>
    public CliException Refused(string path)
    {
        CliException error = _none ? CliErrors.PasswordUnavailable(path)
            : Password is null ? CliErrors.PasswordRequired(path)
            : CliErrors.PasswordInvalid(path);
        return _input is null ? error : CliErrors.ForInput(error, _input);
    }
}
