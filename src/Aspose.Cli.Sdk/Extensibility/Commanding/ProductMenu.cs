using Aspose.Cli.Sdk.Contracts;

namespace Aspose.Cli.Sdk.Extensibility.Commanding;

/// <summary>The menu lines of a product definition: its commands, in help order.</summary>
public static class ProductMenu
{
    /// <summary>Adds one command and the static handler that serves it.</summary>
    /// <param name="product">The product definition.</param>
    /// <param name="create">Creates the command definition; called each time a command tree is built.</param>
    /// <param name="run">Turns the request into the result, inside the font scope and the product guard.</param>
    public static ProductDefinitionBuilder<TSession> Command<TSession, TRequest, TResult>(
        this ProductDefinitionBuilder<TSession> product,
        Func<CommandDefinition<TRequest, TResult>> create,
        Func<TSession, TRequest, TResult> run)
        where TSession : class
        where TResult : ResultEnvelope
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(run);
        return product.AddMenuEntry(context =>
            (create() ?? throw new InvalidOperationException("A command definition factory returned null.")).Create(context, run));
    }
}
