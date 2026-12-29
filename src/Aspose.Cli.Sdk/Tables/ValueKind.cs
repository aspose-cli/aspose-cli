using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.Tables;

/// <summary>
/// How a value of the object table is written in JSON: its schema, how an engine value is
/// written (<c>Encode</c>) and how a value the caller wrote is read (<c>Decode</c>). The form is
/// fixed and does not depend on the document: a color is <c>#RRGGBB</c>, a length is in points,
/// an enumeration value is the engine's member name.
/// </summary>
public abstract class ValueKind
{
    private protected ValueKind(string name, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Name = name;
        Description = description;
    }

    /// <summary>The kind's name in the schema, such as <c>length</c>.</summary>
    public string Name { get; }

    /// <summary>What a value of the kind is, written into the schema.</summary>
    public string Description { get; }

    /// <summary>A new JSON Schema fragment for a value of the kind; <paramref name="refer"/> gives the schema of another kind it holds, such as a list's items.</summary>
    internal abstract JsonObject Schema(Func<ValueKind, JsonObject> refer);

    internal abstract JsonNode? EncodeObject(object? value);

    internal object? DecodeObject(JsonElement value) => DecodeObject(value, NoTableInputs.Instance);

    internal abstract object? DecodeObject(JsonElement value, ITableInputs inputs);
}

/// <summary>A value kind whose engine values are <typeparamref name="T"/>.</summary>
public sealed class ValueKind<T> : ValueKind
{
    private readonly Func<Func<ValueKind, JsonObject>, JsonObject> _schema;
    private readonly Func<T, JsonNode?> _encode;
    private readonly Func<JsonElement, ITableInputs, T> _decode;

    internal ValueKind(string name, string description, Func<Func<ValueKind, JsonObject>, JsonObject> schema, Func<T, JsonNode?> encode, Func<JsonElement, T> decode)
        : this(name, description, schema, encode, decode is null ? throw new ArgumentNullException(nameof(decode)) : (value, _) => decode(value))
    {
    }

    internal ValueKind(string name, string description, Func<Func<ValueKind, JsonObject>, JsonObject> schema, Func<T, JsonNode?> encode, Func<JsonElement, ITableInputs, T> decode)
        : base(name, description)
    {
        _schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _encode = encode ?? throw new ArgumentNullException(nameof(encode));
        _decode = decode ?? throw new ArgumentNullException(nameof(decode));
    }

    /// <summary>Writes an engine value.</summary>
    public JsonNode? Encode(T value) => _encode(value);

    /// <summary>Reads a value the caller wrote.</summary>
    /// <exception cref="TableValueException">The value is not of this kind.</exception>
    public T Decode(JsonElement value) => _decode(value, NoTableInputs.Instance);

    /// <summary>Reads a value the caller wrote, resolving any external files or secrets through <paramref name="inputs"/>.</summary>
    /// <exception cref="TableValueException">The value is not of this kind.</exception>
    public T Decode(JsonElement value, ITableInputs inputs) => _decode(value, inputs ?? throw new ArgumentNullException(nameof(inputs)));

    internal override JsonObject Schema(Func<ValueKind, JsonObject> refer) => _schema(refer);

    internal override JsonNode? EncodeObject(object? value) => _encode((T)value!);

    internal override object? DecodeObject(JsonElement value, ITableInputs inputs) => _decode(value, inputs);
}

internal sealed class NoTableInputs : ITableInputs
{
    public static NoTableInputs Instance { get; } = new();

    public string ResolvePath(string path) => throw Unavailable();

    public byte[] ReadImage(string path) => throw Unavailable();

    public byte[] ReadFile(string path) => throw Unavailable();

    public Secret? ReadSecret(string variable) => throw Unavailable();

    private static InvalidOperationException Unavailable() =>
        new("This value kind reads an external input and requires an ITableInputs.");
}

/// <summary>A value the caller wrote is not of the kind it is given for; the message states the fact.</summary>
public sealed class TableValueException(string message) : Exception(message);

/// <summary>The value kinds of the object table.</summary>
public static class ValueKinds
{
    /// <summary>Text, written as the engine gives it: never trimmed, line breaks kept.</summary>
    public static ValueKind<string?> Text { get; } = new(
        "text", "A string, as the engine gives it.",
        static _ => new JsonObject { ["type"] = "string" },
        static value => value is null ? null : JsonValue.Create(value),
        static value => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Expected("a string", value));

    /// <summary>A whole number in the range of a 32-bit integer.</summary>
    public static ValueKind<int> Integer { get; } = new(
        "integer", "A whole number.",
        static _ => new JsonObject { ["type"] = "integer" },
        static value => JsonValue.Create(value),
        static value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : throw Expected("a whole number", value));

    /// <summary>A whole number in the range of a 16-bit integer, such as a paragraph's depth.</summary>
    public static ValueKind<short> ShortInteger { get; } = new(
        "short-integer", "A whole number from -32768 to 32767.",
        static _ => new JsonObject { ["type"] = "integer", ["minimum"] = short.MinValue, ["maximum"] = short.MaxValue },
        static value => JsonValue.Create(value),
        static value => value.ValueKind == JsonValueKind.Number && value.TryGetInt16(out short number) ? number : throw Expected("a whole number from -32768 to 32767", value));

    /// <summary>One character, such as a bullet's.</summary>
    public static ValueKind<char> Character { get; } = new(
        "character", "A string of one character.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 1 },
        static value => JsonValue.Create(value.ToString()),
        static value => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: 1 } text ? text[0] : throw Expected("one character", value));

    /// <summary>An unsigned whole number, such as an engine id.</summary>
    public static ValueKind<uint> UnsignedInteger { get; } = new(
        "unsigned-integer", "A whole number from 0.",
        static _ => new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = uint.MaxValue },
        static value => JsonValue.Create(value),
        static value => value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out uint number) ? number : throw Expected("a whole number from 0", value));

    /// <summary>A number; an engine value that is not a number (NaN) is written as null.</summary>
    public static ValueKind<double> Number { get; } = new(
        "number", "A number; null where the engine gives NaN.",
        static _ => new JsonObject { ["type"] = "number" },
        static value => double.IsFinite(value) ? JsonValue.Create(value) : null,
        static value => value.ValueKind == JsonValueKind.Number ? Double(value) : throw Expected("a number", value));

    /// <summary>A length in points; an engine value that is not a number (NaN) is written as null.</summary>
    public static ValueKind<float> Length { get; } = new(
        "length", "A length in points; null where the engine gives NaN.",
        static _ => new JsonObject { ["type"] = "number" },
        static value => float.IsFinite(value) ? JsonValue.Create(value) : null,
        static value => value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number) && float.IsFinite(number)
            ? number
            : throw Expected("a number of points", value));

    /// <summary>A number of the engine's single-precision type, such as a duration in seconds.</summary>
    public static ValueKind<float> Single { get; } = new(
        "single", "A number; null where the engine gives NaN.",
        static _ => new JsonObject { ["type"] = "number" },
        static value => float.IsFinite(value) ? JsonValue.Create(value) : null,
        static value => value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number) && float.IsFinite(number)
            ? number
            : throw Expected("a number", value));

    /// <summary>true or false.</summary>
    public static ValueKind<bool> Boolean { get; } = new(
        "boolean", "true or false.",
        static _ => new JsonObject { ["type"] = "boolean" },
        static value => JsonValue.Create(value),
        static value => value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Expected("true or false", value),
        });

    /// <summary>A color as <c>#RRGGBB</c>, upper case; an empty engine color is written as null, and null is read as it.</summary>
    public static ValueKind<Color> Color { get; } = new(
        "color", "A color as #RRGGBB; null where the engine gives an empty color.",
        static _ => new JsonObject { ["type"] = new JsonArray("string", "null"), ["pattern"] = "^#[0-9A-Fa-f]{6}$" },
        static value => value.IsEmpty ? null : JsonValue.Create($"#{value.R:X2}{value.G:X2}{value.B:X2}"),
        static value => value.ValueKind switch
        {
            JsonValueKind.Null => System.Drawing.Color.Empty,
            JsonValueKind.String when value.GetString() is { Length: 7 } text && text[0] == '#'
                && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
                => System.Drawing.Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF),
            _ => throw Expected("a color written #RRGGBB", value),
        });

    /// <summary>A GUID written in the <c>D</c> form.</summary>
    public static ValueKind<Guid> Guid { get; } = new(
        "guid", "A GUID such as 9f1c2c1e-0d6b-4a52-9d0c-8f0a3b1f7e11.",
        static _ => new JsonObject { ["type"] = "string", ["format"] = "uuid" },
        static value => JsonValue.Create(value.ToString("D")),
        static value => value.ValueKind == JsonValueKind.String && System.Guid.TryParseExact(value.GetString(), "D", out Guid parsed)
            ? parsed
            : throw Expected("a GUID such as 9f1c2c1e-0d6b-4a52-9d0c-8f0a3b1f7e11", value));

    /// <summary>
    /// A path of a local file to read, relative to the directory the command runs in; the edit
    /// resolves it and refuses an output that names it.
    /// </summary>
    public static ValueKind<string> File { get; } = new(
        "file", "The path of a local file to read, relative to the directory the command runs in.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        static value => JsonValue.Create(value),
        static (value, inputs) => DecodeFilePath(value, inputs, "a file path"));

    /// <summary>
    /// The path of a local file whose bytes an operation takes, relative to the directory the
    /// command runs in; the edit reads the file under the command's input budget before it opens
    /// the document, and passes its bytes on.
    /// </summary>
    public static ValueKind<byte[]> FileBytes { get; } = new(
        "file-bytes", "The path of a local file whose content the operation takes, relative to the directory the command runs in.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        static _ => null,
        static (value, inputs) => inputs.ReadFile(DecodeFilePath(value, inputs, "a file path")));

    /// <summary>
    /// The path of a local image file, relative to the directory the command runs in; the edit reads
    /// the image and checks it before it opens the document, and passes its bytes on.
    /// </summary>
    public static ValueKind<byte[]> Image { get; } = new(
        "image", "The path of a local image file (PNG, JPEG, GIF, BMP, TIFF and the other bitmap and engine formats the CLI checks; no SVG), relative to the directory the command runs in.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        static _ => null,
        static (value, inputs) => inputs.ReadImage(DecodeFilePath(value, inputs, "an image file path")));

    /// <summary>The name of an environment variable whose value is a secret, such as a password; the edit reads it, and never writes it.</summary>
    public static ValueKind<Secret> SecretVariable { get; } = new(
        "secret-variable", "The name of an environment variable that holds the secret.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        static _ => null,
        static (value, inputs) => value.ValueKind == JsonValueKind.String && value.GetString() is { } name && IsVariableName(name)
            ? inputs.ReadSecret(name) ?? throw new TableValueException($"the environment variable '{name}' is not set or is empty")
            : throw Expected("an environment variable name", value));

    /// <summary>
    /// Text written as a key part of <paramref name="part"/> is, such as an A1 area <c>B2:D10</c> or
    /// a column name <c>C</c>: its form is checked as an address checks it, and what it names is
    /// the engine's to say.
    /// </summary>
    public static ValueKind<string> KeyText(KeyPart part, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string description = TableAddress.Describe(part);
        return new(
            name, $"{char.ToUpperInvariant(description[0])}{description[1..]}.",
            static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
            static value => JsonValue.Create(value),
            value => value.ValueKind == JsonValueKind.String && value.GetString() is { } text && TableAddress.Matches(part, text)
                ? text
                : throw Expected(description, value));
    }

    /// <summary>The address of an object, as read gives it in <c>at</c>; an address argument's value.</summary>
    internal static ValueKind<string> AddressText { get; } = new(
        "address", "An object's address, as read gives it in at.",
        static _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        static value => JsonValue.Create(value),
        static value => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : throw Expected("an address", value));

    /// <summary>A member of the engine's enumeration <typeparamref name="TEnum"/>, by its name.</summary>
    public static ValueKind<TEnum> Enum<TEnum>()
        where TEnum : struct, System.Enum
    {
        string[] names = System.Enum.GetNames<TEnum>();
        return new(
            $"enum:{typeof(TEnum).Name}",
            $"A member name of the engine's {typeof(TEnum).Name}.",
            _ => new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. names.Select(static name => (JsonNode)name)]) },
            static value => JsonValue.Create(System.Enum.GetName(value) ?? Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)),
            value => value.ValueKind == JsonValueKind.String && System.Enum.TryParse(value.GetString(), ignoreCase: false, out TEnum parsed)
                && names.Contains(value.GetString(), StringComparer.Ordinal)
                ? parsed
                : throw new TableValueException($"{Describe(value)} is not a member of {typeof(TEnum).Name}; it is one of: {string.Join(", ", names)}"));
    }

    /// <summary>A value of <paramref name="kind"/>, or null where the engine gives none, such as the placeholder of a shape that is no placeholder.</summary>
    public static ValueKind<T?> Optional<T>(ValueKind<T> kind)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(kind);
        return new(
            $"optional:{kind.Name}",
            $"{kind.Description} null where the engine gives none.",
            refer => new JsonObject { ["anyOf"] = new JsonArray(refer(kind), new JsonObject { ["type"] = "null" }) },
            value => value is { } present ? kind.Encode(present) : null,
            (value, inputs) => value.ValueKind == JsonValueKind.Null ? null : kind.Decode(value, inputs));
    }

    /// <summary>A list of values of <paramref name="item"/>.</summary>
    public static ValueKind<IReadOnlyList<T>> ListOf<T>(ValueKind<T> item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(
            $"list:{item.Name}",
            $"A list; each item: {item.Description}",
            refer => new JsonObject { ["type"] = "array", ["items"] = refer(item) },
            values => new JsonArray([.. values.Select(item.Encode)]),
            (value, inputs) => value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().Select(element => item.Decode(element, inputs))]
                : throw Expected("a list", value));
    }

    /// <summary>A product's own kind, such as a reference to a cell of a chart's workbook.</summary>
    public static ValueKind<T> Create<T>(string name, string description, Func<JsonObject> schema, Func<T, JsonNode?> encode, Func<JsonElement, T> decode)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return new(name, description, _ => schema(), encode, decode);
    }

    /// <summary>A product's own kind whose schema refers to other value kinds through <paramref name="schema"/>'s reference callback.</summary>
    public static ValueKind<T> Create<T>(string name, string description, Func<Func<ValueKind, JsonObject>, JsonObject> schema, Func<T, JsonNode?> encode, Func<JsonElement, T> decode) =>
        new(name, description, schema, encode, decode);

    /// <summary>A product's own kind whose decoder reads external inputs through <see cref="ITableInputs"/>.</summary>
    public static ValueKind<T> Create<T>(string name, string description, Func<Func<ValueKind, JsonObject>, JsonObject> schema, Func<T, JsonNode?> encode, Func<JsonElement, ITableInputs, T> decode) =>
        new(name, description, schema, encode, decode);

    private static string DecodeFilePath(JsonElement value, ITableInputs inputs, string expected)
    {
        // No file name holds a NUL character, so a path that holds one is no path at all.
        if (value.ValueKind != JsonValueKind.String
            || value.GetString() is not { Length: > 0 } path
            || path.Contains('\0', StringComparison.Ordinal))
        {
            throw Expected(expected, value);
        }

        // Windows drops the spaces and dots that end a path's last name, so a last name of only
        // those, '.' and '..' among them, names a directory and no file: the path is not found
        // as the caller wrote it, below the directory that holds it.
        if (Path.GetFileName(path) is { Length: > 0 } last && last.TrimEnd(' ', '.').Length == 0)
        {
            throw CliErrors.FileNotFound(Path.Join(inputs.ResolvePath(Path.Join(Path.GetDirectoryName(path), ".")), last));
        }

        return inputs.ResolvePath(path);
    }

    /// <summary>
    /// Whether <paramref name="name"/> names an environment variable the CLI reads: it is not empty
    /// and holds neither = nor a NUL character.
    /// </summary>
    internal static bool IsVariableName(string name) => name.Length > 0 && name.IndexOfAny(['=', '\0']) < 0;

    /// <summary>
    /// The double a JSON number is read as. A number beyond a double's range, which would be read
    /// as an infinity, is refused: the operation cannot carry it.
    /// </summary>
    /// <param name="number">A JSON number.</param>
    public static double Double(JsonElement number) =>
        number.GetDouble() is var value && double.IsFinite(value)
            ? value
            : throw Expected($"a number from {double.MinValue.ToString("R", CultureInfo.InvariantCulture)} to {double.MaxValue.ToString("R", CultureInfo.InvariantCulture)}", number);

    /// <summary>The refusal of a value that is not what <paramref name="expected"/> says.</summary>
    public static TableValueException Expected(string expected, JsonElement value) =>
        new($"{Describe(value)} is not {expected}");

    /// <summary>A short description of what the caller wrote, which never quotes a long string in full.</summary>
    internal static string Describe(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() is { Length: <= 40 } text ? $"\"{text}\"" : "the string",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        JsonValueKind.Null => "null",
        JsonValueKind.Array => "an array",
        _ => "an object",
    };
}
