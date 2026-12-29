using System.Globalization;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Text;

namespace Aspose.Cli.Sdk.Tables;

/// <summary>One object table read, the same in every product: the document, the subtree, the kinds and the window.</summary>
public sealed record TableReadRequest
{
    /// <summary>The document to read.</summary>
    public required string Input { get; init; }

    /// <summary>The password that opens the input.</summary>
    public Secret? Password { get; init; }

    /// <summary>The address of the object whose subtree is read (<c>--at</c>); null for the whole document.</summary>
    public string? At { get; init; }

    /// <summary>The address of the object the window starts at (<c>--from</c>); null for the first.</summary>
    public string? From { get; init; }

    /// <summary>The kinds listed (<c>--kind</c>); empty for every kind.</summary>
    public IReadOnlyList<string> Kinds { get; init; } = [];

    /// <summary>The most objects one window lists (<c>--max-objects</c>).</summary>
    public int MaxObjects { get; init; } = TableRead.DefaultMaxObjects;
}

/// <summary>One object table search, the same in every product: the document and the search.</summary>
public sealed record TableSearchRequest
{
    /// <summary>The document to search.</summary>
    public required string Input { get; init; }

    /// <summary>The password that opens the input.</summary>
    public Secret? Password { get; init; }

    /// <summary>The search.</summary>
    public required SearchQuery Query { get; init; }
}

/// <summary>
/// The object table's read and search: every object of a subtree in document order, each with
/// all its rows; a window of at most <c>--max-objects</c>, whose <c>next</c> names the object the
/// next window starts at; and the whole document's inventory. A search matches the text rows the
/// table names and reports each match by the object's address.
/// </summary>
public static class TableRead
{
    /// <summary>The objects a window lists when <c>--max-objects</c> is not given.</summary>
    public const int DefaultMaxObjects = 200;

    /// <summary>The most objects a window can list.</summary>
    public const int MaximumObjects = 10_000;

    /// <summary>The option that names where the next window starts.</summary>
    public const string FromOption = "--from";

    /// <summary>Reads a window of objects.</summary>
    public static TableReadOutcome Run<TDocument>(ILicenseState license, ITableDocuments<TDocument> documents, TableReadRequest request)
        where TDocument : class
    {
        ArgumentNullException.ThrowIfNull(license);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(request);

        // The license is applied before the engine opens anything.
        LicenseState state = license.License;
        DocumentTable table = documents.Table;
        var warnings = new EngineWarningLog();
        using IOpenedDocument<TDocument> opened = documents.Open(request.Input, request.Password, warnings);
        object document = opened.Document;
        // An engine's lookup can make in memory the object it finds, such as a row of a grid: the
        // document is counted and the objects selected before --from is looked up.
        TableInventory inventory = Inventory(table, document);
        Located root = request.At is null
            ? new Located(document, null, null, table.Root, table.Root.Name, null)
            : AddressResolver.Resolve(table, document, Parse(table, request.At, "--at"));
        SelectedWindow selected = request.From is null
            ? SelectFirstWindow(table, root, request.Kinds, request.MaxObjects)
            : SelectWindowFrom(table, document, root, request.Kinds, request.From, request.MaxObjects);

        var objects = new List<TableObject>(selected.Items.Count);
        foreach ((object item, ObjectKind kind, string address) in selected.Items)
        {
            objects.Add(new TableObject { At = address, Kind = kind.Name, Props = Read(kind, item, address) });
        }

        return new TableReadOutcome
        {
            Input = FileObjects.Input(request.Input, opened.FormatId, opened),
            Objects = objects,
            Inventory = inventory,
            EngineWarnings = warnings.Warnings.Count == 0 ? null : warnings.Warnings,
            Window = new ResultWindow
            {
                Unit = "object",
                Returned = objects.Count,
                Total = selected.Total,
                Truncated = selected.NextAddress is not null,
                Next = selected.NextAddress is not null ? ResultWindow.Options((FromOption, selected.NextAddress)) : null,
                NotListedUnlessNamed = selected.NotListed.Count == 0 ? null : selected.NotListed,
            },
            Warnings = opened.Warnings.Count == 0 ? null : opened.Warnings,
            License = EnvelopeParts.License(state),
        };
    }

    /// <summary>Searches the text rows the table names.</summary>
    public static TableSearchOutcome Search<TDocument>(ILicenseState license, ITableDocuments<TDocument> documents, TableSearchRequest request)
        where TDocument : class
    {
        ArgumentNullException.ThrowIfNull(license);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(request);

        LicenseState state = license.License;
        DocumentTable table = documents.Table;
        var warnings = new EngineWarningLog();
        using IOpenedDocument<TDocument> opened = documents.Open(request.Input, request.Password, warnings);
        SearchHits<TableHit> hits = request.Query.Collect<TableHit>();
        HashSet<string> searchable =
        [
            .. table.TextRows.Select(static text => text.Kind.Name),
            .. table.EngineSearches.Select(static engine => engine.Kind.Name),
        ];
        foreach ((object item, ObjectKind kind, string address) in Walk(table, opened.Document, table.Root, table.Root.Name, DescendTo(table, searchable)))
        {
            foreach ((ObjectKind _, string row) in table.TextRows.Where(text => text.Kind == kind))
            {
                TableRow? target = kind.RowsOf(item).FirstOrDefault(candidate => candidate.Name == row);
                if (target is null || ReadRow(target, item, address)?.GetValue<string>() is not { } text)
                {
                    continue;
                }

                foreach ((int index, int length) in request.Query.Text.Find(text))
                {
                    if (!hits.Offer(() => new TableHit { At = address, Row = row, Offset = index, Length = length, Text = text.Substring(index, length) }))
                    {
                        goto Done;
                    }
                }
            }

            foreach ((ObjectKind _, string row, Func<object, TextSearch, IEnumerable<TableMatch>> search) in table.EngineSearches.Where(engine => engine.Kind == kind))
            {
                foreach (TableMatch match in AddressResolver.Engine(address, () => search(item, request.Query.Text).ToArray()))
                {
                    if (!hits.Offer(() => new TableHit { At = address, Row = row, Text = match.Text, Rect = match.Rect }))
                    {
                        goto Done;
                    }
                }
            }
        }

    Done:
        return new TableSearchOutcome
        {
            Input = FileObjects.Input(request.Input, opened.FormatId, opened),
            Hits = hits.Hits,
            EngineWarnings = warnings.Warnings.Count == 0 ? null : warnings.Warnings,
            Window = hits.Window(),
            Warnings = opened.Warnings.Count == 0 ? null : opened.Warnings,
            License = EnvelopeParts.License(state),
        };
    }

    /// <summary>
    /// Every object of a subtree in document order: the object, then each placement's objects below
    /// it, through the placements <paramref name="descend"/> admits (all when it is null).
    /// </summary>
    internal static IEnumerable<(object Item, ObjectKind Kind, string Address)> Walk(
        DocumentTable table, object item, ObjectKind kind, string address, Func<Placement, bool>? descend = null) =>
        Walk(table, item, kind, address, descend, depth: 0);

    private static IEnumerable<(object Item, ObjectKind Kind, string Address)> Walk(
        DocumentTable table, object item, ObjectKind kind, string address, Func<Placement, bool>? descend, int depth)
    {
        yield return (item, kind, address);
        foreach ((Placement placement, object child, int index) in Children(table, item, kind, address, descend, depth))
        {
            string below = AddressResolver.Below(table, address, placement, placement.KeyAt(item, child, index));
            foreach ((object, ObjectKind, string) found in Walk(table, child, placement.Kind, below, descend, depth + 1))
            {
                yield return found;
            }
        }
    }

    /// <summary>
    /// The children of an object, each with its position in its placement's list: streamed directly
    /// one placement after another, or sorted together in the order the table declares for the kind.
    /// </summary>
    private static IEnumerable<(Placement Placement, object Child, int Index)> Children(
        DocumentTable table, object item, ObjectKind kind, string address, Func<Placement, bool>? descend, int depth)
    {
        IEnumerable<Placement> placements = table.Placements
            .Where(candidate => candidate.Parent == kind
                && (depth == 0 || !candidate.ListedAtRootOnly)
                && (descend is null || descend(candidate)));
        if (table.OrderOf(kind) is { } positions)
        {
            (Placement Placement, object Child, int Index)[] children = [.. placements
                .SelectMany(placement => AddressResolver.Engine(address, () => placement.Listed(item).ToArray()).Select(found => (placement, found.Item, found.Index)))];
            return AddressResolver.Engine(address, () =>
            {
                Func<object, int> position = positions(item);
                return children.OrderBy(found => position(found.Child)).ToArray();
            });
        }

        return StreamChildren(placements, item, address);
    }

    private static IEnumerable<(Placement Placement, object Child, int Index)> StreamChildren(
        IEnumerable<Placement> placements, object item, string address)
    {
        foreach (Placement placement in placements)
        {
            using IEnumerator<(object Item, int Index)> enumerator = AddressResolver.Engine(address, () => placement.Listed(item).GetEnumerator());
            while (AddressResolver.Engine(address, () => enumerator.MoveNext()))
            {
                (object child, int index) = enumerator.Current;
                yield return (placement, child, index);
            }
        }
    }

    /// <summary>
    /// The objects a read lists below and from <paramref name="root"/>: without --kind every kind
    /// but those listed only when named, which it returns as not listed; with --kind the named
    /// kinds, walking only the placements that lead to one.
    /// </summary>
    internal static ((object Item, ObjectKind Kind, string Address)[] Selected, IReadOnlyList<string> NotListed) Select(
        DocumentTable table, Located root, IReadOnlyCollection<string> named)
    {
        (IEnumerable<(object Item, ObjectKind Kind, string Address)> selected, IReadOnlyList<string> notListed) = EnumerateSelected(table, root, named);
        return ([.. selected], notListed);
    }

    private static (IEnumerable<(object Item, ObjectKind Kind, string Address)> Selected, IReadOnlyList<string> NotListed) EnumerateSelected(
        DocumentTable table, Located root, IReadOnlyCollection<string> named)
    {
        var kinds = new HashSet<string>(named, StringComparer.Ordinal);
        Func<Placement, bool> descend = kinds.Count == 0
            ? static placement => !placement.ListedWhenNamed
            : DescendTo(table, kinds);

        IEnumerable<(object Item, ObjectKind Kind, string Address)> selected = Walk(table, root.Item, root.Kind, root.Address, descend)
            .Where(found => kinds.Count == 0 || kinds.Contains(found.Kind.Name));
        return (selected, kinds.Count == 0 ? ListedWhenNamedBelow(table, root.Kind) : []);
    }

    private static Func<Placement, bool> DescendTo(DocumentTable table, IReadOnlySet<string> kinds)
    {
        HashSet<ObjectKind> reaching = [.. table.Placements.Select(static placement => placement.Kind).Distinct().Where(kind => Reaches(table, kind, kinds))];
        return placement => reaching.Contains(placement.Kind);
    }

    /// <summary>
    /// Selects the first window while retaining only the window items and the single next address;
    /// every matching object is still enumerated so the window total is exact.
    /// </summary>
    private static SelectedWindow SelectFirstWindow(
        DocumentTable table, Located root, IReadOnlyCollection<string> named, int maxObjects)
    {
        (IEnumerable<(object Item, ObjectKind Kind, string Address)> selected, IReadOnlyList<string> unnamed) = EnumerateSelected(table, root, named);
        int limit = Math.Max(0, maxObjects);
        var items = new List<(object Item, ObjectKind Kind, string Address)>();
        string? nextAddress = null;
        int total = 0;
        foreach ((object Item, ObjectKind Kind, string Address) found in selected)
        {
            if (items.Count < limit)
            {
                items.Add(found);
            }
            else if (nextAddress is null)
            {
                int occurrence = items.Count(prior => prior.Address == found.Address);
                nextAddress = FormatCursor(found.Address, occurrence);
            }

            total++;
        }

        return new SelectedWindow(items, total, nextAddress, unnamed);
    }

    /// <summary>
    /// Selects a continuation window from <paramref name="fromAddress"/> after materializing the
    /// selection, matching the stream directly so colliding or duplicate keys page cleanly without
    /// triggering ambiguity errors or loops.
    /// </summary>
    private static SelectedWindow SelectWindowFrom(
        DocumentTable table, object document, Located root, IReadOnlyCollection<string> named, string fromAddress, int maxObjects)
    {
        ((object Item, ObjectKind Kind, string Address)[] selected, IReadOnlyList<string> unnamed) = Select(table, root, named);
        (string rawAddress, int occurrence) = SplitCursor(fromAddress);
        TableAddress parsed = Parse(table, rawAddress, FromOption);
        int start = FindOccurrence(selected, rawAddress, occurrence);
        if (start < 0)
        {
            string display = fromAddress;
            if (occurrence == 0 || FindOccurrence(selected, rawAddress, 0) < 0)
            {
                display = AddressResolver.Resolve(table, document, parsed).Address;
                start = FindOccurrence(selected, display, occurrence);
            }

            if (start < 0)
            {
                throw CliErrors.OptionInvalid(FromOption, $"{display} is not among the objects this read selects");
            }
        }

        int limit = Math.Max(0, maxObjects);
        int count = Math.Min(limit, selected.Length - start);
        int next = start + count;
        return new SelectedWindow(
            selected[start..next],
            selected.Length - start,
            next < selected.Length ? FormatCursor(selected, next) : null,
            unnamed);
    }

    private static (string Address, int Occurrence) SplitCursor(string text)
    {
        if (text.Length > 2 && text[0] == '+' && text.IndexOf(':', 1) is int colon and > 1
            && int.TryParse(text.AsSpan(1, colon - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int occurrence)
            && occurrence >= 1)
        {
            return (text[(colon + 1)..], occurrence);
        }

        return (text, 0);
    }

    private static int FindOccurrence((object Item, ObjectKind Kind, string Address)[] selected, string address, int occurrence)
    {
        int seen = 0;
        for (int index = 0; index < selected.Length; index++)
        {
            if (selected[index].Address == address)
            {
                if (seen == occurrence)
                {
                    return index;
                }

                seen++;
            }
        }

        return -1;
    }

    private static string FormatCursor((object Item, ObjectKind Kind, string Address)[] selected, int index)
    {
        string address = selected[index].Address;
        int occurrence = 0;
        for (int i = 0; i < index; i++)
        {
            if (selected[i].Address == address)
            {
                occurrence++;
            }
        }

        return FormatCursor(address, occurrence);
    }

    private static string FormatCursor(string address, int occurrence) =>
        occurrence == 0 ? address : $"+{occurrence.ToString(CultureInfo.InvariantCulture)}:{address}";

    private readonly record struct SelectedWindow(
        IReadOnlyList<(object Item, ObjectKind Kind, string Address)> Items,
        int Total,
        string? NextAddress,
        IReadOnlyList<string> NotListed);

    /// <summary>
    /// Whether <paramref name="kind"/> or a kind placed anywhere below it is one of
    /// <paramref name="named"/>: each kind is visited once, so a kind that holds itself, directly
    /// or through others, ends the search.
    /// </summary>
    private static bool Reaches(DocumentTable table, ObjectKind kind, IReadOnlySet<string> named)
    {
        var seen = new HashSet<ObjectKind> { kind };
        var pending = new Queue<ObjectKind>([kind]);
        while (pending.TryDequeue(out ObjectKind? current))
        {
            if (named.Contains(current.Name))
            {
                return true;
            }

            foreach (Placement placement in table.Placements.Where(candidate => candidate.Parent == current && !candidate.ListedAtRootOnly))
            {
                if (seen.Add(placement.Kind))
                {
                    pending.Enqueue(placement.Kind);
                }
            }
        }

        return false;
    }

    /// <summary>The kinds listed only when named that sit anywhere below <paramref name="kind"/>, in the table's order.</summary>
    private static IReadOnlyList<string> ListedWhenNamedBelow(DocumentTable table, ObjectKind kind)
    {
        var below = new HashSet<ObjectKind>();
        var pending = new Queue<ObjectKind>([kind]);
        while (pending.TryDequeue(out ObjectKind? parent))
        {
            foreach (Placement placement in table.Placements.Where(candidate => candidate.Parent == parent))
            {
                if (below.Add(placement.Kind))
                {
                    pending.Enqueue(placement.Kind);
                }
            }
        }

        return [.. table.Placements.Where(placement => placement.ListedWhenNamed && below.Contains(placement.Kind))
            .Select(static placement => placement.Kind.Name).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The whole document's inventory, by the table's keys in declaration order: a kind is read
    /// when its objects are of a kind the table places, which read lists.
    /// </summary>
    internal static TableInventory Inventory(DocumentTable table, object document)
    {
        IReadOnlyDictionary<string, long> counts = table.Count(document);
        IReadOnlyList<ObjectKind> listed = table.Kinds;
        var read = new Dictionary<string, long>(StringComparer.Ordinal);
        var notRead = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (InventoryKind kind in table.InventoryKinds)
        {
            (kind.Kind is not null && listed.Contains(kind.Kind) ? read : notRead)[kind.Key] = counts.GetValueOrDefault(kind.Key);
        }

        return new TableInventory { Read = read, NotRead = notRead };
    }
    private static JsonObject Read(ObjectKind kind, object item, string address)
    {
        try
        {
            return kind.Read(item);
        }
        catch (RowReadException failure)
        {
            throw TableErrors.RowRead(null, address, failure);
        }
    }

    private static JsonNode? ReadRow(TableRow row, object item, string address)
    {
        try
        {
            return row.Read(item);
        }
        catch (Exception exception) when (ExceptionOrigin.FromEngine(exception))
        {
            throw TableErrors.Engine(null, address, row.Name, exception);
        }
    }

    private static TableAddress Parse(DocumentTable table, string text, string option)
    {
        try
        {
            return TableAddress.Parse(table, text);
        }
        catch (TableValueException invalid)
        {
            throw CliErrors.OptionInvalid(option, invalid.Message);
        }
    }

    /// <summary>Checks an address an option gives, before any document is opened.</summary>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> naming the option.</exception>
    public static void CheckAddress(DocumentTable table, string text, string option) =>
        _ = Parse(table, option == FromOption ? SplitCursor(text).Address : text, option);
}
