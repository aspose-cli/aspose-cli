using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;

namespace Aspose.Cli.Host.Invocation;

/// <summary>Invocation-scoped, bounded secret lookup through an explicitly supplied environment source.</summary>
internal sealed class EnvironmentSecrets(Func<string, string?> source, ResourceBudgetLedger budgets)
{
    private readonly Func<string, string?> _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly ResourceBudgetLedger _budgets = budgets ?? throw new ArgumentNullException(nameof(budgets));
    private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    /// <summary>
    /// Returns a named value once per invocation; missing and empty values remain distinct. The
    /// option or operation field that names the variable has refused a name the CLI does not read.
    /// </summary>
    public string? Read(string name)
    {
        lock (_gate)
        {
            _budgets.Cancellation.ThrowIfCancellationRequested();
            if (_values.TryGetValue(name, out string? cached)) { return cached; }
            string? value = _source(name);
            _budgets.Consume(ResourceBudgetKinds.SecretCharacters, value?.Length ?? 0,
                "characters", "environment-secret");
            _values.Add(name, value);
            return value;
        }
    }
}
