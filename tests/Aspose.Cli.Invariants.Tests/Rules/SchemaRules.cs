using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aspose.Cli.TestKit;
using Aspose.Cli.TestKit.Scenarios;
using Xunit;

namespace Aspose.Cli.Invariants.Tests;

// Result and operation schemas. Each case judges one result schema, or one definition of an ops
// schema, so that a contract change to one command or operation clears its own cases.
internal static partial class ContractRules
{
    private static readonly Regex CamelCaseName = new("^[a-z][a-zA-Z0-9]*$", RegexOptions.CultureInvariant);
    private static readonly Regex NameWords = new("[A-Z]?[a-z0-9]+|[A-Z]+(?![a-z])", RegexOptions.CultureInvariant);

    /// <summary>
    /// The integer fields C-R18 reads as a document position, ordinal or level, which count from 1:
    /// pages, slides, blocks, sections, rows and table columns, a sheet's or chart's position or
    /// index, outline and list levels, the 1-based anchors and range ends that address one of them,
    /// the nth match, revision numbers, and the pages or slides a result lists. <c>start</c>
    /// is left out on purpose: it is a character offset (slides search) or the first page number
    /// (page numbering), which the rule excludes.
    /// </summary>
    private static readonly HashSet<string> OneBasedNames = new(StringComparer.Ordinal)
    {
        "page", "pages", "slide", "slides", "block", "blocks", "section", "sections", "row", "rows", "col", "column",
        "position", "index", "indexes", "level", "listLevel", "headingLevel", "maxLevel", "startPage", "startSlide",
        "at", "after", "from", "to", "first", "last", "nth", "occurrence", "revision", "revisions",
        "pagesTouched", "slidesTouched", "scannedPagesSuspected",
    };

    /// <summary>The abbreviations C-R20 bans as a word of a field name, and the abbreviated names it bans whole.</summary>
    private static readonly HashSet<string> AbbreviatedWords = new(StringComparer.Ordinal) { "col", "cols", "bg" };
    private static readonly HashSet<string> AbbreviatedNames = new(StringComparer.Ordinal) { "hAlign", "vAlign" };

    /// <summary>
    /// C-R20's fixed names: a font size is <c>fontSize</c> and a fill <c>fillColor</c>. A
    /// <c>size</c> beside font fields is a font size; the fill names are listed here.
    /// </summary>
    private static readonly HashSet<string> FontFieldNames = new(StringComparer.Ordinal) { "font", "latinFont", "eastAsianFont", "bold", "italic" };

    private static readonly HashSet<string> FillNames = new(StringComparer.Ordinal) { "bg", "bgColor", "background", "backgroundColor", "fill", "fillColour" };

    /// <summary>One-letter names that are not abbreviations: coordinates.</summary>
    private static readonly HashSet<string> CoordinateNames = new(StringComparer.Ordinal) { "x", "y" };

    // rule-exemptions: begin
    /// <summary>
    /// C-R33 exceptions: enums where <c>none</c> is a real choice an agent makes, not the absence of
    /// a value, by schema id and path.
    /// </summary>
    private static readonly Dictionary<(string Schema, string Path), string> RealNoneChoices = new()
    {
    };
    // rule-exemptions: end

    /// <summary>C-R33: boolean names that say "contains" or a state without has&lt;Noun&gt; or an adjective.</summary>
    private static readonly Regex BannedBooleanName = new("^is[A-Z]|.(Present|Exists)$", RegexOptions.CultureInvariant);

    /// <summary>C-R33: names of timestamps, which are ISO-8601 strings with <c>format: date-time</c>.</summary>
    private static readonly Regex DateName = new("^(date|time|timestamp)$|[a-z](Date|Time|Utc|At|Timestamp)$", RegexOptions.CultureInvariant);

    private static readonly string[] FileCore = ["path", "format", "sizeBytes"];

    /// <summary>The license mode block a result carries only when it ran unlicensed (C-R33).</summary>
    private const string LicenseMode = "v4/common/license";

    /// <summary>
    /// The schema subjects whose names and values C-R17, C-R18, C-R20 and C-R33 judge: every one but
    /// those of a schema generated from a product's object table (<see cref="PublishedSchema.IsObjectTable"/>).
    /// There a kind, a row, an argument and each of their values is the engine's own name, its
    /// positions count as the engine counts them, and a row path joins the engine's members with
    /// dots, because "a name, a value and a unit follow the engine's object model" (AGENTS.md,
    /// Contract). The SDK's table contracts (<c>v4/common/table-*</c>) are not generated from a
    /// table: their names are ours, and the rules judge them like any other schema.
    /// </summary>
    private static IEnumerable<SchemaSubject> NamedByUs(CliCatalog catalog) =>
        PublishedSchema.Subjects(catalog).Where(static subject => !PublishedSchema.IsObjectTable(subject.SchemaId));

    private static IEnumerable<InvariantCase> R17Schemas(CliCatalog catalog)
    {
        // Format ids and check codes keep their own spelling (C-R17's exceptions).
        HashSet<string> exempt = new(
            catalog.Products.SelectMany(static product => product.ReadFormats.Concat(product.ConvertFormats).Concat(product.RenderFormats))
                .Concat(catalog.Diagnostics.Keys),
            StringComparer.Ordinal);
        foreach (SchemaSubject subject in NamedByUs(catalog))
        {
            yield return Check("C-R17", subject.Name, () =>
                from node in subject.Nodes()
                let values = PublishedSchema.Enum(node.Node)
                where values is not null
                let bad = values.Where(value => !CommandTree.Kebab().IsMatch(value) && !exempt.Contains(value)).ToArray()
                where bad.Length > 0
                select $"{Located(node.Path)}: enum values {string.Join(", ", bad)} are not lowercase kebab-case");
        }
    }

    private static IEnumerable<InvariantCase> R18(CliCatalog catalog)
    {
        foreach (SchemaSubject subject in NamedByUs(catalog))
        {
            // An error's details.index is an operation's position in its batch, which counts from 0
            // as the ops array it indexes does (ops[0]); the other one-based names of details stay judged.
            bool details = subject.SchemaId.StartsWith(ErrorSchema, StringComparison.Ordinal) || subject.SchemaId.EndsWith("-details", StringComparison.Ordinal);
            yield return Check("C-R18", subject.Name, () =>
                subject.Properties().Where(property => OneBasedNames.Contains(property.Name) && !(details && property.Name == "index")).SelectMany(OneBased));
        }

        static IEnumerable<string> OneBased(SchemaProperty property)
        {
            string[] types = PublishedSchema.Types(property.Schema);
            if (types.Contains("integer"))
            {
                return Minimum(property.Path, property.Schema);
            }
            return types.Contains("array") && property.Schema["items"] is JsonObject items && PublishedSchema.Types(items).Contains("integer")
                ? Minimum(property.Path + "[]", items)
                : [];
        }

        static IEnumerable<string> Minimum(string path, JsonObject node)
        {
            string? minimum = node["minimum"]?.ToJsonString();
            if (minimum == "1" || node["exclusiveMinimum"]?.ToJsonString() == "0")
            {
                yield break;
            }
            yield return $"{path}: minimum {minimum ?? "absent"}, not 1";
        }
    }

    private static IEnumerable<InvariantCase> R20(CliCatalog catalog)
    {
        foreach (SchemaSubject subject in PublishedSchema.Subjects(catalog))
        {
            // A schema generated from an object table spells its kinds, rows and arguments as the
            // engine does (NamedByUs); the from-to ranges and the secrets of its operations are
            // names of ours, so those two aspects stay judged there.
            bool table = PublishedSchema.IsObjectTable(subject.SchemaId);
            foreach (NameAspect aspect in Enum.GetValues<NameAspect>())
            {
                if (table && aspect is not (NameAspect.Ranges or NameAspect.Secrets))
                {
                    continue;
                }
                if (PublishedSchema.IsOps(subject.SchemaId) || aspect is NameAspect.Spelling or NameAspect.FixedNames or NameAspect.Variants)
                {
                    yield return Check("C-R20", $"{subject.Name} {aspect.ToString().ToLowerInvariant()}", () =>
                        FieldNames(subject).Where(item => item.Aspect == aspect).Select(static item => item.Message));
                }
            }
        }
    }

    /// <summary>
    /// C-R20 on the names one subject declares: camelCase and no abbreviation everywhere, no
    /// variant named <c>type</c> in ops or results; in ops also no <c>from</c>/<c>to</c> range,
    /// secrets named <c>*PasswordEnv</c> and a source file's password <c>sourcePasswordEnv</c>.
    /// </summary>
    private static IEnumerable<(NameAspect Aspect, string Message)> FieldNames(SchemaSubject subject)
    {
        bool ops = PublishedSchema.IsOps(subject.SchemaId);
        foreach (SchemaProperty property in subject.Properties())
        {
            string name = property.Name;
            if (!CamelCaseName.IsMatch(name))
            {
                yield return (NameAspect.Spelling, $"{property.Path}: not camelCase");
            }
            if (AbbreviatedNames.Contains(name)
                || NameWords.Matches(name).Any(word => AbbreviatedWords.Contains(word.Value.ToLowerInvariant()))
                || (name.Length == 1 && !CoordinateNames.Contains(name)))
            {
                yield return (NameAspect.Spelling, $"{property.Path}: abbreviated name");
            }
            if (name == "size" && FontFieldNames.Any(font => property.Owner["properties"]?[font] is not null))
            {
                yield return (NameAspect.FixedNames, $"{property.Path}: a font size is named fontSize");
            }
            if (FillNames.Contains(name) && IsColor(subject.SchemaId, property.Schema))
            {
                yield return (NameAspect.FixedNames, $"{property.Path}: a fill is named fillColor");
            }
            if (name == "type" && IsVariant(subject.SchemaId, property.Schema))
            {
                yield return (NameAspect.Variants, $"{property.Path}: a variant named type, not kind");
            }
            if (!ops)
            {
                continue;
            }
            if (name == "to" && property.Owner["properties"]?["from"] is not null
                && !(property.OwnerPath.Length == 0 && subject.Definition is { } op && SourceAndDestination.Contains((subject.SchemaId, op))))
            {
                yield return (NameAspect.Ranges, $"{property.Path}: to ends a from-to range; a range names its ends first and last");
            }
            // A boolean holds no secret, such as a table row that says whether a password protects the object.
            if (name.Contains("assword", StringComparison.Ordinal) && !name.EndsWith("PasswordEnv", StringComparison.Ordinal) && name != "passwordEnv"
                && PublishedSchema.Resolve(subject.SchemaId, property.Schema).Node["type"]?.GetValue<string>() != "boolean")
            {
                yield return (NameAspect.Secrets, $"{property.Path}: a secret is named *PasswordEnv");
            }
            if (name == "passwordEnv" && property.Owner["properties"]?["path"] is not null)
            {
                yield return (NameAspect.Secrets, $"{property.Path}: the source file's password is named sourcePasswordEnv");
            }
        }
        if (ops && subject.Definition is { } listed && SourceAndDestination.Contains((subject.SchemaId, listed))
            && PublishedSchema.Definition(subject.SchemaId, listed)["properties"] is var own
            && (own?["from"] is null || own?["to"] is null))
        {
            yield return (NameAspect.Ranges, "from and to: listed as a source and a destination but no longer declared; update the list");
        }
    }

    /// <summary>
    /// The operations whose <c>from</c> and <c>to</c> are a source range and the cell it lands at,
    /// not the two ends of one range (C-N178).
    /// </summary>
    private static readonly HashSet<(string Schema, string Op)> SourceAndDestination = [];

    /// <summary>The parts of C-R20's name rules, one case each, since each is a fix of its own.</summary>
    private enum NameAspect
    {
        /// <summary>camelCase and no abbreviation.</summary>
        Spelling,

        /// <summary>fontSize and fillColor.</summary>
        FixedNames,

        /// <summary>A variant is named kind, not type.</summary>
        Variants,

        /// <summary>No from-to range in ops.</summary>
        Ranges,

        /// <summary>Secrets named *PasswordEnv, a source file's sourcePasswordEnv.</summary>
        Secrets,
    }

    /// <summary>Whether a field holds a color: a string, or a reference to a color definition.</summary>
    private static bool IsColor(string schemaId, JsonObject schema) =>
        schema["$ref"]?.GetValue<string>() is { } reference
            ? reference.EndsWith("/color", StringComparison.Ordinal)
            : PublishedSchema.Types(schema).SequenceEqual(["string"]);

    /// <summary>Whether a field holds one of a fixed set of variants: an enum or constants.</summary>
    private static bool IsVariant(string schemaId, JsonObject schema) =>
        PublishedSchema.Shape(schemaId, schema, values: false).Split(" | ").All(static shape => shape == "enum");

    private static IEnumerable<InvariantCase> R31(CliCatalog catalog)
    {
        foreach (string id in PublishedSchema.ResultIds(catalog))
        {
            var subject = new SchemaSubject(id, null);
            yield return Check("C-R31", $"{id} fields", () => FileObjects(subject, FileAspect.Fields));
            yield return Check("C-R31", $"{id} outputs", () => FileObjects(subject, FileAspect.Outputs));
        }
        foreach (InvariantCase sample in FilePathSamples(catalog))
        {
            yield return sample;
        }
        foreach (InvariantCase sample in ChosenUnits(catalog))
        {
            yield return sample;
        }
    }

    /// <summary>What one C-R31 case judges of a result's file objects, each a fix of its own.</summary>
    private enum FileAspect
    {
        /// <summary>The fields of every input, compared side and output.</summary>
        Fields,

        /// <summary>The shape of a multi-file <c>outputs</c> list.</summary>
        Outputs,
    }

    /// <summary>The file objects of one result, as far as <paramref name="aspect"/> judges them.</summary>
    private static IEnumerable<string> FileObjects(SchemaSubject subject, FileAspect aspect)
    {
        bool compare = subject.SchemaId.EndsWith("compare-result", StringComparison.Ordinal);
        foreach (SchemaProperty property in subject.Properties())
        {
            IEnumerable<string> problems = property.Name switch
            {
                "outputs" => aspect == FileAspect.Outputs ? Outputs(subject.SchemaId, property) : [],
                _ when aspect == FileAspect.Outputs => [],
                "source" when IsFileObject(subject.SchemaId, property.Schema) => FileObject(subject.SchemaId, property, producedFile: false),
                "input" => FileObject(subject.SchemaId, property, producedFile: false),
                "left" or "right" when compare && IsFileObject(subject.SchemaId, property.Schema) => FileObject(subject.SchemaId, property, producedFile: false),
                "output" => FileObject(subject.SchemaId, property, producedFile: true),
                _ => [],
            };
            foreach (string problem in problems)
            {
                yield return problem;
            }
        }

        static bool IsFileObject(string id, JsonObject schema) =>
            PublishedSchema.Resolve(id, schema).Node["properties"]?["path"] is not null;
    }

    /// <summary>
    /// The differences of one file object from <c>{path, format, sizeBytes, encrypted}</c>, all
    /// required but a produced file's <c>encrypted</c>;
    /// a <c>required</c> beside a reference adds to the referenced schema's.
    /// </summary>
    private static IEnumerable<string> FileObject(string id, SchemaProperty property, bool producedFile)
    {
        JsonObject node = PublishedSchema.Resolve(id, property.Schema).Node;
        if (node["properties"] is not JsonObject properties)
        {
            yield return $"{property.Path}: a {string.Join("/", PublishedSchema.Types(node))}, not the file object";
            yield break;
        }
        string[] expected = [.. FileCore, "encrypted"];
        string[] declared = [.. properties.Select(static pair => pair.Key)];
        HashSet<string> required = [.. PublishedSchema.Required(node), .. PublishedSchema.Required(property.Schema)];
        string[] missing = [.. expected.Where(name => !declared.Contains(name) && !(producedFile && name == "encrypted"))];
        string[] extra = [.. declared.Where(name => !expected.Contains(name))];
        string[] optional = [.. expected.Where(name => declared.Contains(name) && !required.Contains(name) && !(producedFile && name == "encrypted"))];
        if (missing.Length > 0)
        {
            yield return $"{property.Path}: lacks {string.Join(", ", missing)}";
        }
        if (extra.Length > 0)
        {
            yield return $"{property.Path}: has {string.Join(", ", extra)}";
        }
        if (optional.Length > 0)
        {
            yield return $"{property.Path}: {string.Join(", ", optional)} optional";
        }
    }

    /// <summary>
    /// The differences of a multi-file list from a flat <c>{&lt;unit&gt;?, path, format, sizeBytes, encrypted?}</c>,
    /// all required but the unit and <c>encrypted</c>, which a file reports when its format can carry a password (C-B11).
    /// </summary>
    private static IEnumerable<string> Outputs(string id, SchemaProperty property)
    {
        (string listId, JsonObject list) = PublishedSchema.Resolve(id, property.Schema);
        if (list["items"] is not JsonObject declaredItems)
        {
            yield return $"{property.Path}: not a list of file objects";
            yield break;
        }
        (string itemId, JsonObject item) = PublishedSchema.Resolve(listId, declaredItems);
        if (item["properties"] is not JsonObject properties)
        {
            yield return $"{property.Path}[]: a {string.Join("/", PublishedSchema.Types(item))}, not a file object";
            yield break;
        }
        string[] declared = [.. properties.Select(static pair => pair.Key)];
        string[] required = PublishedSchema.Required(item);
        string[] missing = [.. FileCore.Where(name => !declared.Contains(name))];
        string[] optional = [.. FileCore.Where(name => declared.Contains(name) && !required.Contains(name))];
        string[] nested =
        [
            .. properties.Where(pair => !FileCore.Contains(pair.Key) && pair.Value is JsonObject schema
                    && PublishedSchema.Shape(itemId, schema, values: false) is var shape
                    && (shape.StartsWith("object", StringComparison.Ordinal) || shape.StartsWith("array", StringComparison.Ordinal)))
                .Select(static pair => pair.Key),
        ];
        string[] extra = [.. declared.Where(name => !FileCore.Contains(name) && name != "encrypted" && !nested.Contains(name))];
        if (!declared.Contains("encrypted"))
        {
            missing = [.. missing, "encrypted"];
        }
        if (missing.Length > 0)
        {
            yield return $"{property.Path}[]: lacks {string.Join(", ", missing)}";
        }
        if (required.Contains("encrypted"))
        {
            yield return $"{property.Path}[]: encrypted required, though a format that cannot carry a password omits it";
        }
        if (optional.Length > 0)
        {
            yield return $"{property.Path}[]: {string.Join(", ", optional)} optional";
        }
        if (nested.Length > 0)
        {
            yield return $"{property.Path}[]: not flat ({string.Join(", ", nested)})";
        }
        if (UnitsARunChooses.TryGetValue((id, property.Path), out UnitChoice? exception))
        {
            // The listed units are optional and exactly these, or the exception no longer matches.
            string[] declaredUnits = [.. extra.Order(StringComparer.Ordinal)];
            if (!declaredUnits.SequenceEqual(exception.Units.Order(StringComparer.Ordinal)) || extra.Any(name => required.Contains(name)))
            {
                yield return $"{property.Path}[]: declares {string.Join(", ", extra)}, not the optional units {string.Join(", ", exception.Units)} its exception lists";
            }
        }
        else if (extra.Length > 1)
        {
            yield return $"{property.Path}[]: {string.Join(", ", extra)} beside the file fields, not one unit field";
        }
    }

    // rule-exemptions: begin
    /// <summary>
    /// The outputs lists whose items name one of several units, the one a run chooses with an
    /// option of the command; every item of a run names the same one. The generated schemas cannot
    /// state that the units exclude each other, so the run sample <c>ChosenUnits</c> checks it.
    /// </summary>
    private static readonly Dictionary<(string Schema, string Path), UnitChoice> UnitsARunChooses = new()
    {
        [("v4/pdf/extract-result", "outputs")] = new("pdf extract", "--what", ["page", "name"],
            "pdf extract names each image or table by the page it comes from and each attachment by the name the document gives it, never used as its file name; the form data names neither; --what chooses which (security fixes S9, 2026-10-21)")
        {
            Fixture = "pdf.media",
            Unitless = ["forms"],
            Arguments = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["forms"] = ["--form-format", "json"] },
        },
    };
    // rule-exemptions: end

    /// <summary>
    /// The units an outputs list may name, the command whose option chooses one for a run, and why;
    /// <see cref="Fixture"/> names the input its runs read when the product's own sample lacks
    /// what some value writes, such as media; <see cref="Unitless"/> lists the values whose files
    /// name no unit at all, and <see cref="Arguments"/> what a value's run needs beside it.
    /// </summary>
    private sealed record UnitChoice(string Command, string Option, string[] Units, string Reason)
    {
        public string? Fixture { get; init; }

        public string[] Unitless { get; init; } = [];

        public IReadOnlyDictionary<string, string[]> Arguments { get; init; } = new Dictionary<string, string[]>(StringComparer.Ordinal);
    }

    /// <summary>
    /// C-R32: a read requires its input and window and lists its units with their count; a search
    /// requires its input, pattern, hits and window, and a hit is the matched text with the text
    /// around it as context. A product that reads and searches through its object table
    /// (<see cref="PublishedSchema.IsObjectTableProduct"/>) reads objects, which its window
    /// counts (<c>window.total</c>), and its hit is the matched text at an object's row, at an
    /// offset into that row's text, which a read of the address returns: there a read requires
    /// <c>objects</c> beside its input and window, and a search its input, hits and window, and
    /// each hit the matched text, the address and the row.
    /// </summary>
    private static IEnumerable<InvariantCase> R32(CliCatalog catalog)
    {
        foreach (string id in PublishedSchema.ResultIds(catalog))
        {
            bool table = id.Split('/') is [_, var product, ..] && PublishedSchema.IsObjectTableProduct(catalog, product);
            if (id.EndsWith("-read", StringComparison.Ordinal) || id.EndsWith("/read-result", StringComparison.Ordinal))
            {
                yield return Check("C-R32", $"{id} input", () => ReadShape(id, units: false, table));
                yield return Check("C-R32", $"{id} units", () => ReadShape(id, units: true, table));
            }
            else if (id.EndsWith("search-result", StringComparison.Ordinal))
            {
                yield return Check("C-R32", $"{id} input", () => SearchShape(id, hits: false, table));
                yield return Check("C-R32", $"{id} hits", () => SearchShape(id, hits: true, table));
            }
        }

        static IEnumerable<string> ReadShape(string id, bool units, bool table)
        {
            JsonObject root = PublishedSchema.Document(id);
            string[] required = PublishedSchema.Required(root);
            if (!units)
            {
                foreach (string name in new[] { "input", "window" }.Where(name => !required.Contains(name)))
                {
                    yield return $"does not require {name}";
                }
                yield break;
            }
            if (table)
            {
                if (!required.Contains("objects"))
                {
                    yield return "does not require objects";
                }
                yield break;
            }
            bool listed = required.Any(name => name.EndsWith("Count", StringComparison.Ordinal)
                && required.Contains(name[..^"Count".Length] + "s"));
            if (!listed)
            {
                yield return "does not require a <unit>Count and its <units> list";
            }
        }

        static IEnumerable<string> SearchShape(string id, bool hits, bool table)
        {
            JsonObject root = PublishedSchema.Document(id);
            string[] required = PublishedSchema.Required(root);
            if (!hits)
            {
                string[] names = table ? ["input", "hits", "window"] : ["input", "pattern", "hits", "window"];
                foreach (string name in names.Where(name => !required.Contains(name)))
                {
                    yield return $"does not require {name}";
                }
                yield break;
            }
            if (root["properties"]?["hits"]?["items"] is not JsonObject declared)
            {
                yield break;
            }
            JsonObject hit = PublishedSchema.Resolve(id, declared).Node;
            if (!PublishedSchema.Required(hit).Contains("text"))
            {
                string[] instead = [.. PublishedSchema.Required(hit).Where(static name => name is "snippet" or "value" or "match")];
                yield return $"hits[] does not require text{(instead.Length > 0 ? $" (it has {string.Join(", ", instead)})" : string.Empty)}";
            }
            if (table)
            {
                foreach (string name in new[] { "at", "row" }.Where(name => !PublishedSchema.Required(hit).Contains(name)))
                {
                    yield return $"hits[] does not require {name}, the object and the row whose text it was found in";
                }
                yield break;
            }
            // text is the match itself and context the text around it, never offsets into a text the hit does not return.
            if (hit["properties"]?["context"] is null)
            {
                yield return "hits[] has no context beside the matched text";
            }
            string[] offsets = [.. new[] { "start", "length" }.Where(name => hit["properties"]?[name] is not null)];
            if (offsets.Length > 0)
            {
                yield return $"hits[] has {string.Join(", ", offsets)}, offsets into a text it does not return";
            }
        }
    }

    private static IEnumerable<InvariantCase> R33(CliCatalog catalog)
    {
        foreach (SchemaSubject subject in NamedByUs(catalog))
        {
            if (!PublishedSchema.IsOps(subject.SchemaId))
            {
                yield return Check("C-R33", $"{subject.Name} envelope", () => Envelope(subject.SchemaId));
            }
            yield return Check("C-R33", $"{subject.Name} none", () => NoneValues(subject));
            yield return Check("C-R33", $"{subject.Name} names", () => ValueNames(subject));
        }
    }

    /// <summary>
    /// C-R33: a result has no top-level <c>kind</c> and does not require the license mode block. A
    /// result is a schema whose top level declares <c>schema</c>, as every command's result does; an
    /// item schema such as <c>v4/common/table-object</c>, whose <c>kind</c> names the kind of
    /// the object it reads, is no result.
    /// </summary>
    private static IEnumerable<string> Envelope(string id)
    {
        JsonObject root = PublishedSchema.Document(id);
        if (root["properties"]?["kind"] is not null && root["properties"]?["schema"] is not null)
        {
            yield return "top-level kind";
        }
        if (PublishedSchema.Required(root).Contains("license")
            && root["properties"]?["license"]?["$ref"]?.GetValue<string>() is { } license
            && PublishedSchemas.IdOf(license) == LicenseMode)
        {
            yield return "requires license, which a licensed run omits";
        }
    }

    /// <summary>C-R33: no enum offers <c>none</c> for "no value" but the listed real choices, each of which must still match.</summary>
    private static IEnumerable<string> NoneValues(SchemaSubject subject)
    {
        string[] exceptions =
        [
            .. RealNoneChoices.Keys.Where(key => key.Schema == subject.SchemaId
                    && (subject.Definition is { } definition ? key.Path.StartsWith(definition + ".", StringComparison.Ordinal) : !subject.OpsRoot))
                .Select(static key => key.Path),
        ];
        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (SchemaNode node in subject.Nodes())
        {
            if (PublishedSchema.Enum(node.Node)?.Contains("none") != true)
            {
                continue;
            }
            string path = subject.Definition is { } definition ? PublishedSchema.Join(definition, node.Path) : node.Path;
            if (exceptions.Contains(path))
            {
                matched.Add(path);
                continue;
            }
            yield return $"{Located(node.Path)}: \"none\" as a value; omit the field instead";
        }
        foreach (string path in exceptions.Where(path => !matched.Contains(path)))
        {
            yield return $"the none exception for {path} no longer matches; remove it";
        }
    }

    /// <summary>
    /// C-R33: no boolean is named <c>is*</c>, <c>*Present</c> or <c>*Exists</c>; a timestamp is a
    /// <c>date-time</c> string.
    /// </summary>
    private static IEnumerable<string> ValueNames(SchemaSubject subject)
    {
        foreach (SchemaProperty property in subject.Properties())
        {
            string[] types = PublishedSchema.Types(property.Schema);
            if (types.Contains("boolean") && BannedBooleanName.IsMatch(property.Name))
            {
                yield return $"{property.Path}: a boolean says \"contains\" as has<Noun> and a state as an adjective";
            }
            if (types.Contains("string") && DateName.IsMatch(property.Name) && property.Schema["format"]?.GetValue<string>() != "date-time")
            {
                yield return $"{property.Path}: a timestamp without format date-time";
            }
        }
    }

    private static string Located(string path) => path.Length == 0 ? "the schema" : path;

    /// <summary>Entries in <see cref="RealNoneChoices"/> that match no judged schema node offering <c>none</c>.</summary>
    internal static IEnumerable<(string Schema, string Path)> StaleRealNoneChoices(CliCatalog catalog)
    {
        var live = new HashSet<(string Schema, string Path)>();
        foreach (SchemaSubject subject in NamedByUs(catalog))
        {
            if (subject.OpsRoot)
            {
                continue;
            }
            foreach (SchemaNode node in subject.Nodes())
            {
                if (PublishedSchema.Enum(node.Node)?.Contains("none") == true)
                {
                    string path = subject.Definition is { } definition ? PublishedSchema.Join(definition, node.Path) : node.Path;
                    live.Add((subject.SchemaId, path));
                }
            }
        }
        return RealNoneChoices.Keys.Where(key => !live.Contains(key));
    }

    /// <summary>Entries in <see cref="SourceAndDestination"/> that match no live ops definition declaring <c>from</c> and <c>to</c>.</summary>
    internal static IEnumerable<(string Schema, string Op)> StaleSourceAndDestination(CliCatalog catalog)
    {
        var live = new HashSet<(string Schema, string Op)>();
        foreach (SchemaSubject subject in PublishedSchema.Subjects(catalog))
        {
            if (PublishedSchema.IsOps(subject.SchemaId)
                && subject.Definition is { } op
                && PublishedSchema.Definition(subject.SchemaId, op)["properties"] is { } own
                && own["from"] is not null
                && own["to"] is not null)
            {
                live.Add((subject.SchemaId, op));
            }
        }
        return SourceAndDestination.Where(key => !live.Contains(key));
    }
}

/// <summary>
/// Schema-rule exception tables stay honest even when an entire schema or definition disappears
/// (so per-subject checks never visit it).
/// </summary>
public sealed class SchemaRulesExemptionTests
{
    [Fact]
    public void RealNoneChoices_EveryEntryMatchesALiveSchemaNode()
    {
        string[] stale = [.. ContractRules.StaleRealNoneChoices(CliCatalog.Current)
            .Select(static entry => $"{entry.Schema}:{entry.Path}")];
        Assert.True(stale.Length == 0,
            "RealNoneChoices names schemas or paths that no longer exist or offer 'none': " + string.Join(", ", stale));
    }

    [Fact]
    public void SourceAndDestination_EveryEntryMatchesALiveOpsDefinition()
    {
        string[] stale = [.. ContractRules.StaleSourceAndDestination(CliCatalog.Current)
            .Select(static entry => $"{entry.Schema}#{entry.Op}")];
        Assert.True(stale.Length == 0,
            "SourceAndDestination names ops definitions that no longer exist or declare from/to: " + string.Join(", ", stale));
    }
}
