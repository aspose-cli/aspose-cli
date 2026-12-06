namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>Recognizes the system's refusal of a file another program holds.</summary>
public static class FileAccessProbe
{
    /// <summary>Recognizes native sharing and lock violations without treating parser IO failures as locks.</summary>
    public static bool IsSharingViolation(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        // HRESULT_FROM_WIN32: ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.
        return exception.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);
    }
}
