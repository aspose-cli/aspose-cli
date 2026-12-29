using System.Text.RegularExpressions;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.Sdk.Text;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Text;
using PdfFont = Aspose.Pdf.Text.Font;

namespace Aspose.Cli.Product.Pdf.Engine.Mapping;

internal static partial class PdfTable
{
    /// <summary>The table, built on first use, once every kind is initialized.</summary>
    internal static DocumentTable<Document> Definition => Built.Value;

    private static class Built
    {
        internal static readonly DocumentTable<Document> Value = Build();
    }

    private static DocumentTable<Document> Build()
    {
        var table = new DocumentTable<Document>(DocumentKind);
        PlacePages(table);
        PlaceBookmarks(table);
        PlaceDocumentObjects(table);
        PdfActions.Declare(table);
        table.SearchesWith(TextKind, "text", Search);
        table.Inventory(PdfInventory.Kinds, PdfInventory.Count);
        return table;
    }

    private static void PlacePages(DocumentTable<Document> table)
    {
        table.Place(DocumentKind, TaggedContentKind, new Locator<Document, Document>
        {
            Segment = "taggedContent",
            Find = static (d, _) => d,
            List = static _ => [],
            KeyOf = static (_, _) => Key.None,
        });
        table.Place(DocumentKind, PageKind, new Locator<Document, Page>
        {
            Segment = "page",
            Key = [KeyPart.Ordinal],
            Find = static (d, key) => key.Ordinal() <= d.Pages.Count ? d.Pages[key.Ordinal()] : null,
            // The engine's enumeration: in evaluation mode it gives the first pages only, while Pages.Count is the document's.
            List = static d => Each(d.Pages),
            KeyOf = static (_, page) => Key.Of(page.Number),
            Delete = static (d, page) => d.Pages.Delete(page.Number),
            ListedWhenNamed = true,
        });
        table.Adds(DocumentKind, PageKind, new Adder<Document, Page>
        {
            Name = "page",
            Description = "Document.Pages.Insert(pageNumber), a new empty page, or Pages.Insert(pageNumber, page), a copy of a page of this document; without pageNumber Pages.Add() or Pages.Add(page), at the end",
            Arguments =
            [
                Argument.Optional("pageNumber", ValueKinds.Integer, "The number, from 1, the new page has; the page there and those after it move one on. Not given, the page goes last."),
                Argument.Address("page", PageKind, "A page of this document the new page is a copy of; not given, the new page is empty, of the engine's default size.", required: false),
            ],
            Create = static (d, a) => (a.Has("pageNumber"), a.Has("page")) switch
            {
                (true, true) => d.Pages.Insert(a.Get<int>("pageNumber"), a.Get<Page>("page")),
                (true, false) => d.Pages.Insert(a.Get<int>("pageNumber")),
                (false, true) => d.Pages.Add(a.Get<Page>("page")),
                _ => d.Pages.Add(),
            },
        });
        table.Place(PageKind, TextKind, new Locator<Page, Page>
        {
            Segment = "text",
            Find = static (p, _) => p,
            List = static p => [p],
            KeyOf = static (_, _) => Key.None,
            ListedWhenNamed = true,
        });
        table.Place(PageKind, AreaKind, new Locator<Page, PdfArea>
        {
            Segment = "area",
            Key = [KeyPart.Text],
            Find = static (p, key) => PdfValues.ParseRectangle(key.Name()) is { } rect ? new PdfArea(p, rect) : null,
            List = static _ => [],
            KeyOf = static (_, area) => Key.Of(area.Rect.ToString()),
        });
        table.Place(PageKind, AnnotationKind, new Locator<Page, Annotation>
        {
            Segment = "annotation",
            Key = [KeyPart.Ordinal],
            Find = static (p, key) => key.Ordinal() <= p.Annotations.Count ? p.Annotations[key.Ordinal()] : null,
            List = static p => p.Annotations,
            KeyOf = static (p, annotation) => Key.Of(Position(p.Annotations, annotation)),
            Positional = true,
            Delete = static (p, annotation) => p.Annotations.Delete(annotation),
            ListedWhenNamed = true,
        });
        table.Adds(PageKind, AnnotationKind, new Adder<Page, Annotation>
        {
            Name = "link",
            Description = "new LinkAnnotation(page, rect) { Action = new GoToURIAction(uri) }, then Page.Annotations.Add(link); it goes last among the page's annotations",
            Arguments =
            [
                Argument.Of("rect", PdfValues.Rectangle, "The link's rectangle, LLX,LLY,URX,URY in points."),
                Argument.Of("uri", ValueKinds.Text, "The address the link opens."),
            ],
            Create = static (p, a) =>
            {
                var link = new LinkAnnotation(p, a.Get<Rectangle?>("rect") ?? throw TableErrors.InvalidArguments("rect is LLX,LLY,URX,URY"))
                {
                    Action = new GoToURIAction(a.Get<string>("uri")),
                };
                p.Annotations.Add(link);
                // The collection gives its own object for the new link, the last one.
                return p.Annotations[p.Annotations.Count];
            },
        });
        table.Place(PageKind, FontKind, new Locator<Page, PdfFont>
        {
            Segment = "font",
            Key = [KeyPart.Ordinal],
            // A page that uses no font has no font collection: Resources.Fonts is null.
            Find = static (p, key) => p.Resources.Fonts is { } fonts && key.Ordinal() <= fonts.Count ? fonts[key.Ordinal()] : null,
            List = static p => p.Resources.Fonts is { } fonts ? fonts : Enumerable.Empty<PdfFont>(),
            KeyOf = static (p, font) => Key.Of(Position(p.Resources.Fonts!, font)),
            Positional = true,
            ListedWhenNamed = true,
        });
        table.Place(PageKind, LayerKind, new Locator<Page, Layer>
        {
            Segment = "layer",
            Key = [KeyPart.Text],
            FindAll = static (p, key) => [.. (p.Layers ?? []).Where(layer => string.Equals(layer.Id, key.Name(), StringComparison.Ordinal))],
            List = static p => p.Layers ?? [],
            KeyOf = static (_, layer) => Key.Of(layer.Id),
            ListedWhenNamed = true,
        });
    }

    private static void PlaceBookmarks(DocumentTable<Document> table)
    {
        table.Place(DocumentKind, BookmarkKind, new Locator<Document, OutlineItemCollection>
        {
            Segment = "bookmark",
            Key = [KeyPart.Ordinal],
            Find = static (d, key) => key.Ordinal() <= d.Outlines.Count ? d.Outlines[key.Ordinal()] : null,
            List = static d => Each(d.Outlines),
            KeyOf = static (_, item) => Key.Of(OutlinePosition(item)),
            Delete = static (d, item) => d.Outlines.Remove(item),
            ListedWhenNamed = true,
        });
        table.Place(BookmarkKind, BookmarkKind, new Locator<OutlineItemCollection, OutlineItemCollection>
        {
            Segment = "bookmark",
            Key = [KeyPart.Ordinal],
            Find = static (o, key) => key.Ordinal() <= o.Count ? o[key.Ordinal()] : null,
            List = static o => Each(o),
            KeyOf = static (_, item) => Key.Of(OutlinePosition(item)),
            Delete = static (o, item) => o.Remove(item),
            ListedWhenNamed = true,
        });
        table.Adds(DocumentKind, BookmarkKind, new Adder<Document, OutlineItemCollection>
        {
            Name = "bookmark",
            Description = BookmarkAdd + ", then Document.Outlines.Add(item); it goes last",
            Arguments = BookmarkArguments(),
            Create = static (d, a) =>
            {
                OutlineItemCollection item = NewBookmark(d.Outlines, a);
                d.Outlines.Add(item);
                return d.Outlines.Last;
            },
        });
        table.Adds(BookmarkKind, BookmarkKind, new Adder<OutlineItemCollection, OutlineItemCollection>
        {
            Name = "bookmark",
            Description = BookmarkAdd + ", then the parent's OutlineItemCollection.Add(item); it goes last",
            Arguments = BookmarkArguments(),
            Create = static (o, a) =>
            {
                o.Add(NewBookmark(RootOf(o), a));
                return o.Last;
            },
        });
    }

    private const string BookmarkAdd = "new OutlineItemCollection(Document.Outlines) { Title = title, Destination = new GoToAction(page) }, without a Destination when page is not given";

    private static IReadOnlyList<Argument> BookmarkArguments() =>
    [
        Argument.Of("title", ValueKinds.Text, "OutlineItemCollection.Title."),
        Argument.Address("page", PageKind, "The page the bookmark leads to, through new GoToAction(page).", required: false),
    ];

    private static OutlineItemCollection NewBookmark(OutlineCollection outlines, Arguments arguments)
    {
        var item = new OutlineItemCollection(outlines) { Title = arguments.Get<string>("title") };
        if (arguments.Has("page"))
        {
            item.Destination = new GoToAction(arguments.Get<Page>("page"));
        }

        return item;
    }

    /// <summary>The document's outline collection a bookmark belongs to, through its parents.</summary>
    private static OutlineCollection RootOf(OutlineItemCollection item)
    {
        Outlines? current = item;
        while (current is OutlineItemCollection child)
        {
            current = child.Parent;
        }

        return current as OutlineCollection ?? throw new InvalidOperationException("A bookmark's parents end in no outline collection.");
    }

    /// <summary>A bookmark's position among its siblings, from 1, counted along OutlineItemCollection.Prev.</summary>
    private static int OutlinePosition(OutlineItemCollection item)
    {
        int position = 1;
        for (OutlineItemCollection? previous = item.Prev; previous is not null; previous = previous.Prev)
        {
            position++;
        }

        return position;
    }

    private static void PlaceDocumentObjects(DocumentTable<Document> table)
    {
        table.Place(DocumentKind, FieldKind, new Locator<Document, Field>
        {
            Segment = "field",
            Key = [KeyPart.Text],
            FindAll = static (d, key) => [.. Fields(d).Where(field => string.Equals(field.FullName, key.Name(), StringComparison.Ordinal))],
            List = static d => Fields(d),
            KeyOf = static (_, field) => Key.Of(field.FullName),
            Delete = static (d, field) => d.Form.Delete(field),
            ListedWhenNamed = true,
        });
        table.Place(DocumentKind, AttachmentKind, new Locator<Document, PdfAttachment>
        {
            Segment = "attachment",
            Key = [KeyPart.Ordinal],
            Find = static (d, key) => key.Ordinal() <= d.EmbeddedFiles.Count && d.EmbeddedFiles[key.Ordinal()] is { } file
                ? new PdfAttachment(file, key.Ordinal())
                : null,
            // The enumeration: EmbeddedFiles.Keys throws on a document without attachments (known issue PDF-ATTACHMENT-KEYS-EMPTY).
            List = static d => Attachments(d.EmbeddedFiles),
            KeyOf = static (_, attachment) => Key.Of(attachment.Position),
            // Keys holds the name tree's keys in the enumeration's order; with an attachment present it reads.
            Delete = static (d, attachment) => d.EmbeddedFiles.DeleteByKey(d.EmbeddedFiles.Keys[attachment.Position - 1]),
        });
        table.Adds(DocumentKind, AttachmentKind, new Adder<Document, PdfAttachment>
        {
            Name = "attachment",
            Description = "Document.EmbeddedFiles.Add(new FileSpecification(stream, name, description)): the engine writes name to both Name and UnicodeName, and keys the file by its name, or by the name and a number when the name is taken",
            Arguments =
            [
                Argument.Of("file", ValueKinds.FileBytes, "The file to embed; its content is read under the command's input budget."),
                Argument.Of("name", ValueKinds.Text, "The name the file has in the document."),
                Argument.Optional("description", ValueKinds.Text, "FileSpecification.Description."),
            ],
            Create = static (d, a) =>
            {
                var contents = new MemoryStream(a.Get<byte[]>("file"));
                var file = a.Has("description")
                    ? new FileSpecification(contents, a.Get<string>("name"), a.Get<string>("description"))
                    : new FileSpecification(contents, a.Get<string>("name"));
                // The engine keys each file in the name tree, whose keys Keys holds in the enumeration's
                // order; a document without attachments has none, and Keys throws on it
                // (known issue PDF-ATTACHMENT-KEYS-EMPTY). The new attachment is the one under the key
                // no attachment had before: a damaged entry, which equals no object the engine gave
                // before, has its key too.
                string[] before = d.EmbeddedFiles.Count == 0 ? [] : [.. d.EmbeddedFiles.Keys];
                d.EmbeddedFiles.Add(file);
                string[] after = [.. d.EmbeddedFiles.Keys];
                int position = Array.IndexOf(after, after.Except(before, StringComparer.Ordinal).Single()) + 1;
                return new PdfAttachment(d.EmbeddedFiles[position], position);
            },
        });
        table.Place(DocumentKind, PageLabelKind, new Locator<Document, PdfPageLabel>
        {
            Segment = "pageLabel",
            Key = [KeyPart.Index],
            Find = static (d, key) => PageLabels(d.PageLabels).FirstOrDefault(label => label.PageIndex == key.Index()),
            List = static d => PageLabels(d.PageLabels),
            KeyOf = static (_, label) => Key.Of(label.PageIndex),
            Delete = static (_, label) => label.Labels.RemoveLabel(label.PageIndex),
        });
        table.Adds(DocumentKind, PageLabelKind, new Adder<Document, PdfPageLabel>
        {
            Name = "pageLabel",
            Description = "Document.PageLabels.UpdateLabel(pageIndex, new PageLabel()): a label of the engine's defaults that starts at the page, replacing one that starts there",
            Arguments = [Argument.Of("pageIndex", ValueKinds.Integer, "The engine's index of the page the label starts at, from 0.")],
            Create = static (d, a) =>
            {
                d.PageLabels.UpdateLabel(a.Get<int>("pageIndex"), new PageLabel());
                return new PdfPageLabel(d.PageLabels, a.Get<int>("pageIndex"));
            },
        });
        table.Place(DocumentKind, InfoKind, new Locator<Document, PdfInfoEntry>
        {
            Segment = "info",
            Key = [KeyPart.Text],
            Find = static (d, key) => d.Info.ContainsKey(key.Name()) && !DocumentInfo.IsPredefinedKey(key.Name()) ? new PdfInfoEntry(d.Info, key.Name()) : null,
            List = static d => d.Info.Keys.Where(key => !DocumentInfo.IsPredefinedKey(key)).Select(key => new PdfInfoEntry(d.Info, key)),
            KeyOf = static (_, entry) => Key.Of(entry.Key),
            Delete = static (_, entry) => entry.Info.Remove(entry.Key),
        });
        table.Adds(DocumentKind, InfoKind, new Adder<Document, PdfInfoEntry>
        {
            Name = "info",
            Description = "Document.Info.Add(key, value)",
            Arguments =
            [
                Argument.Of("key", ValueKinds.Text, "The entry's key."),
                Argument.Of("value", ValueKinds.Text, "The entry's value."),
            ],
            Create = static (d, a) =>
            {
                string key = a.Get<string>("key");
                if (DocumentInfo.IsPredefinedKey(key))
                {
                    throw TableErrors.InvalidArguments($"'{key}' is a predefined Document.Info key (DocumentInfo.IsPredefinedKey), not a custom info entry");
                }

                d.Info.Add(key, a.Get<string>("value"));
                return new PdfInfoEntry(d.Info, key);
            },
        });
        table.Place(DocumentKind, XmpKind, new Locator<Document, PdfXmpEntry>
        {
            Segment = "xmp",
            Key = [KeyPart.Text],
            Find = static (d, key) => d.Metadata.ContainsKey(key.Name()) ? new PdfXmpEntry(d.Metadata, key.Name()) : null,
            List = static d => d.Metadata.Keys.Select(key => new PdfXmpEntry(d.Metadata, key)),
            KeyOf = static (_, entry) => Key.Of(entry.Key),
        });
    }

    private const int MaxFieldDepth = 64;
    private const int MaxVisitedFields = 100_000;

    /// <summary>
    /// Every terminal field of the form, once: Document.Form's fields as the engine enumerates
    /// them, where a node the engine gives as the untyped Field, which holds no value of its own,
    /// stands for the fields its kids are, Field[1] to Field[Count], at any depth. A typed field,
    /// such as TextBoxField or RadioButtonField, is a terminal field with its controls. Nameless
    /// widgets (empty FullName) cannot be addressed as <c>field/&lt;name&gt;</c> and are omitted.
    /// </summary>
    internal static IReadOnlyList<Field> Fields(Document document)
    {
        var results = new List<Field>();
        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        int visited = 0;
        CollectTerminal(Each(document.Form.Cast<Field>()), ancestors, depth: 0, ref visited, results);
        return results;
    }

    private static void CollectTerminal(
        IEnumerable<Field> fields, HashSet<string> ancestors, int depth, ref int visited, List<Field> results)
    {
        if (depth >= MaxFieldDepth || visited >= MaxVisitedFields)
        {
            return;
        }

        foreach (Field field in fields)
        {
            if (++visited > MaxVisitedFields)
            {
                return;
            }

            if (field.GetType() != typeof(Field))
            {
                if (!string.IsNullOrEmpty(field.FullName))
                {
                    results.Add(field);
                }

                continue;
            }

            // Aspose.PDF returns fresh wrapper instances from Field[i], so ReferenceEquals cannot
            // detect cyclic /Kids; track non-empty ancestor names along the active path alongside
            // depth and a total-visit cap (which also bounds unnamed branching cycles).
            string name = field.FullName ?? string.Empty;
            if (name.Length > 0 && !ancestors.Add(name))
            {
                continue;
            }

            try
            {
                Field[] kids = [.. Kids(field)];
                if (kids.Length == 0)
                {
                    if (name.Length > 0)
                    {
                        results.Add(field);
                    }

                    continue;
                }

                CollectTerminal(kids, ancestors, depth + 1, ref visited, results);
            }
            finally
            {
                if (name.Length > 0)
                {
                    ancestors.Remove(name);
                }
            }
        }
    }

    private static IEnumerable<Field> Kids(Field field)
    {
        for (int index = 1; index <= field.Count; index++)
        {
            if (field[index] is Field kid)
            {
                yield return kid;
            }
        }
    }

    /// <summary>
    /// Non-null embedded files with their true 1-based slot ordinals in <paramref name="files"/>,
    /// so a null entry in a damaged name tree does not shift the positions of later attachments.
    /// </summary>
    private static IEnumerable<PdfAttachment> Attachments(EmbeddedFileCollection files)
    {
        int position = 0;
        foreach (FileSpecification? file in files)
        {
            position++;
            if (file is not null)
            {
                yield return new PdfAttachment(file, position);
            }
        }
    }

    /// <summary>
    /// The objects an engine collection's enumerator gives, one by one; a null it gives, as for a
    /// page of a damaged file, is no object. Copying the collection would go through its Count,
    /// which in evaluation mode counts objects the enumerator does not give.
    /// </summary>
    internal static IEnumerable<T> Each<T>(IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            if (item is not null)
            {
                yield return item;
            }
        }
    }

    /// <summary>An object's position, from 1, in an engine collection that gives the same object each time.</summary>
    private static int Position<T>(IEnumerable<T> items, T item)
        where T : class
    {
        int position = 1;
        foreach (T candidate in items)
        {
            if (ReferenceEquals(candidate, item))
            {
                return position;
            }

            position++;
        }

        throw new InvalidOperationException("The object is not in its parent's collection.");
    }

    /// <summary>
    /// The page labels the engine gives, by the page index each starts at; an index whose label it
    /// gives as null, as for a damaged entry of the number tree, has no label.
    /// </summary>
    internal static IEnumerable<PdfPageLabel> PageLabels(PageLabelCollection labels) =>
        labels.GetPages().Where(index => labels.GetLabel(index) is not null).Select(index => new PdfPageLabel(labels, index));

    /// <summary>
    /// The engine's search of a page's text: Page.Accept(new TextFragmentAbsorber(regex, new
    /// TextSearchOptions(true))), the pattern escaped when it is literal; each fragment gives its
    /// text and its Rectangle.
    /// </summary>
    private static IEnumerable<TableMatch> Search(Page page, TextSearch query)
    {
        Regex regex = query.Expression ?? new Regex(
            Regex.Escape(query.Pattern),
            (query.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));
        var absorber = new TextFragmentAbsorber(regex, new TextSearchOptions(true));
        page.Accept(absorber);
        foreach (TextFragment fragment in absorber.TextFragments)
        {
            yield return new TableMatch(fragment.Text, fragment.Rectangle.ToString());
        }
    }
}
