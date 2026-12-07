namespace Aspose.Cli.Sdk.Contracts;

/// <summary>
/// The one way the CLI reports the resources a document names that its engine was given nothing
/// for: by address, as the engine gave it, in a <c>REMOTE_RESOURCES_BLOCKED</c> warning
/// (<see cref="Warning.Resources"/>) or an error's details.
/// </summary>
public static class OmittedResources
{
    /// <summary>The most addresses a report lists; its count is the total.</summary>
    public const int Listed = 20;

    /// <summary>
    /// The longest address a report writes whole, past any ordinary path or URL: a document can
    /// name an address of any length.
    /// </summary>
    public const int Length = 2048;

    /// <summary>
    /// The distinct addresses in ordinal order, the first <see cref="Listed"/> of them as a report
    /// writes them (<see cref="Warning.Resources"/>), and how many distinct addresses there are.
    /// </summary>
    /// <param name="addresses">Every address reported, in any order, each as often as it came.</param>
    public static (IReadOnlyList<string> Listed, int Count) List(IEnumerable<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        string[] distinct = [.. addresses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        return ([.. distinct.Take(Listed).Select(Written)], distinct.Length);
    }

    /// <summary>The completeness warning that reports <paramref name="addresses"/>, or null when there are none.</summary>
    /// <param name="addresses">Every address reported, in any order, each as often as it came.</param>
    public static Warning? Report(IEnumerable<string> addresses)
    {
        (IReadOnlyList<string> listed, int count) = List(addresses);
        return count == 0 ? null : new Warning(WarningCodes.RemoteResourcesBlocked, "The document names resources the engine was given nothing for.")
        {
            Resources = listed,
            Count = count,
            AffectsCompleteness = true,
        };
    }

    // A cut that would fall inside a surrogate pair leaves the pair out whole.
    private static string Written(string address)
    {
        if (address.Length <= Length)
        {
            return address;
        }

        const int Half = Length / 2;
        int head = char.IsHighSurrogate(address[Half - 1]) ? Half - 1 : Half;
        int tail = char.IsLowSurrogate(address[^Half]) ? Half - 1 : Half;
        return address[..head] + "..." + address[^tail..];
    }
}
