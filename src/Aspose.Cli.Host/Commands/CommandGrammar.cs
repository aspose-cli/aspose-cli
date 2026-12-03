using System.CommandLine;
using System.Globalization;
using System.Reflection;
using Aspose.Cli.Host.Invocation;

namespace Aspose.Cli.Host.Commands;

/// <summary>A described command and the product whose command root it sits under, if any.</summary>
/// <param name="Command">The command's document, with its path from the executable.</param>
/// <param name="Product">
/// The product whose command root declares this command's owner where the tree is assembled;
/// <see langword="null"/> for a host command.
/// </param>
/// <param name="Group">Whether the command only groups subcommands.</param>
internal sealed record OwnedCommand(CommandDocument Command, string? Product, bool Group);

internal static class CommandGrammar
{
    /// <summary>
    /// Describes every public command under <paramref name="root"/>, in ordinal path order, with
    /// the product that owns it: the one a command root names in its invocation policy. A hidden
    /// command or option is left out, and so are a hidden command's subcommands.
    /// </summary>
    public static IReadOnlyList<OwnedCommand> Describe(Command root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var result = new List<OwnedCommand>();
        Visit(root, string.Empty, owner: null, result);
        return result
            .OrderBy(static command => command.Command.Path, StringComparer.Ordinal)
            .ToArray();
    }

    private static void Visit(
        Command command,
        string parent,
        string? owner,
        ICollection<OwnedCommand> result)
    {
        string path = parent.Length == 0
            ? command.Name
            : parent + " " + command.Name;
        owner = command.Policy().ProductId ?? owner;
        result.Add(new OwnedCommand(new CommandDocument
        {
            Path = path,
            Description = command.Description,
            Options = command.Options
                .OrderBy(static option => option.Name, StringComparer.Ordinal)
                .Select(Describe)
                .ToArray(),
            Arguments = command.Arguments
                .Select(Describe)
                .ToArray(),
        }, owner, command.Subcommands.Count > 0));
        foreach (Command child in command.Subcommands)
        {
            Visit(child, path, owner, result);
        }
    }

    private static CommandOption Describe(Option option)
    {
        ParameterMetadata metadata = option.GetParameterMetadata();
        string? type = TypeName(option.ValueType);
        return new CommandOption
        {
            Name = option.Name,
            Aliases = option.Aliases.Count == 0 ? null : [.. option.Aliases.Order(StringComparer.Ordinal)],
            Type = type,
            MaximumArity = Limit(option.ValueType, option.Arity),
            Required = option.Required,
            Recursive = option.Recursive,
            Default = option.HasDefaultValue && !metadata.LiteralSecret ? ReadDefault(option) : null,
            AllowedValues = Listed(type, OptionCompletions.Read(option)),
            Secret = metadata.Secret,
            ValueSource = ContractName(metadata.ValueSource),
            InputKind = ContractName(metadata.InputKind),
            Description = option.Description,
        };
    }

    private static CommandArgument Describe(Argument argument)
    {
        ParameterMetadata metadata = argument.GetParameterMetadata();
        string type = TypeName(argument.ValueType)!;
        return new CommandArgument
        {
            Name = argument.Name,
            Type = type,
            InputKind = ContractName(metadata.InputKind),
            ValueSource = ContractName(metadata.ValueSource),
            Secret = metadata.Secret,
            MaximumArity = Limit(argument.ValueType, argument.Arity),
            Required = argument.Arity.MinimumNumberOfValues > 0,
            Default = argument.HasDefaultValue && !metadata.LiteralSecret ? ReadDefault(argument) : null,
            AllowedValues = Listed(type, OptionCompletions.Read(argument)),
            Description = argument.Description,
        };
    }

    /// <summary>The contract name of what a value names; none when it names nothing to read, so the document omits it.</summary>
    private static string? ContractName(InputKind kind) => kind == InputKind.None ? null : kind.ToContractName();

    /// <summary>The contract name of where a value comes from; none for the command line, so the document omits it.</summary>
    private static string? ContractName(ParameterValueSource source) =>
        source == ParameterValueSource.CommandLine ? null : source.ToContractName();

    /// <summary>
    /// The most values a list takes in all, when it has a limit; none when the type says it: a
    /// single value is one and a list without a limit takes any number.
    /// </summary>
    private static int? Limit(Type type, ArgumentArity arity) =>
        type.IsArray && arity.MaximumNumberOfValues < ArgumentArity.ZeroOrMore.MaximumNumberOfValues
            ? arity.MaximumNumberOfValues
            : null;

    /// <summary>The values a parameter accepts, when they are fewer than its type's; a boolean accepts both of its type's.</summary>
    private static IReadOnlyList<string>? Listed(string? type, IReadOnlyList<string> values) =>
        values.Count == 0 || type == "boolean" ? null : values;

    private static string? ReadDefault(object symbol)
    {
        PropertyInfo? property = symbol.GetType().GetProperty(
            "DefaultValueFactory",
            BindingFlags.Public | BindingFlags.Instance);
        if (property?.GetValue(symbol) is not Delegate factory)
        {
            return null;
        }
        try
        {
            object? value = factory.DynamicInvoke([null]);
            return value switch
            {
                null => null,
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable =>
                    formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };
        }
        catch (Exception)
        {
            return "<context-dependent>";
        }
    }

    /// <summary>A value type in the schema's words; none for an option that takes no value, such as <c>--help</c>.</summary>
    private static string? TypeName(Type type)
    {
        Type effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective == typeof(void) ? null
            : effective.IsArray ? TypeName(effective.GetElementType()!) + "[]"
            : Type.GetTypeCode(effective) switch
            {
                TypeCode.Boolean => "boolean",
                TypeCode.Int32 or TypeCode.Int64 => "integer",
                TypeCode.String => "string",
                _ => throw new InvalidOperationException($"The command schema has no word for the value type '{effective}'."),
            };
    }
}
