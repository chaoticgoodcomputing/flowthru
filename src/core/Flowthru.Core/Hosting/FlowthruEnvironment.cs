namespace Flowthru.Hosting;

/// <summary>
/// Resolves the name of the environment a host runs in, for
/// <c>RegisterCatalog&lt;TCatalog&gt;().SelectEnvironment(…)</c> and for
/// choosing an <c>appsettings.{Environment}.json</c> file (ADR 0011).
/// </summary>
/// <remarks>
/// Precedence: the <c>--env &lt;name&gt;</c> (or <c>--env=&lt;name&gt;</c>)
/// argument, then <c>DOTNET_ENVIRONMENT</c>, then
/// <c>ASPNETCORE_ENVIRONMENT</c> (so a host embedding Flowthru in ASP.NET
/// Core follows the same switch as the API), then <see cref="Default"/>.
/// Blank values are skipped.
/// </remarks>
public static class FlowthruEnvironment
{
  /// <summary>The command-line flag that names the environment.</summary>
  public const string Flag = "--env";

  /// <summary>The environment used when nothing names one.</summary>
  public const string Default = "Development";

  /// <summary>The environment variables consulted, in order.</summary>
  public static IReadOnlyList<string> Variables { get; } =
    ["DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT"];

  /// <summary>
  /// Resolve the environment name from <paramref name="args"/> and the
  /// process environment variables.
  /// </summary>
  public static string Resolve(IReadOnlyList<string> args) =>
    Resolve(args, Environment.GetEnvironmentVariable);

  /// <summary>
  /// Resolve the environment name from <paramref name="args"/> and
  /// <paramref name="getVariable"/> (an environment-variable lookup).
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <c>--env</c> is given without a value.
  /// </exception>
  public static string Resolve(IReadOnlyList<string> args, Func<string, string?> getVariable)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(getVariable);
    return FromArgumentOrVariables(FromArgs(args), getVariable);
  }

  /// <summary>
  /// Resolve the environment name from an already-parsed <c>--env</c> value
  /// (<paramref name="argument"/>, <c>null</c> when none was given) and the
  /// process environment variables. A host that parses its arguments once
  /// (<c>FlowthruCli</c>) uses this rather than re-reading them.
  /// </summary>
  public static string FromArgumentOrVariables(string? argument) =>
    FromArgumentOrVariables(argument, Environment.GetEnvironmentVariable);

  /// <summary>
  /// Resolve the environment name from an already-parsed <c>--env</c> value
  /// and <paramref name="getVariable"/> (an environment-variable lookup).
  /// </summary>
  public static string FromArgumentOrVariables(string? argument, Func<string, string?> getVariable)
  {
    ArgumentNullException.ThrowIfNull(getVariable);
    if (!string.IsNullOrWhiteSpace(argument))
      return argument.Trim();

    foreach (var variable in Variables)
    {
      var value = getVariable(variable);
      if (!string.IsNullOrWhiteSpace(value))
        return value.Trim();
    }
    return Default;
  }

  /// <summary>
  /// The value of the last <c>--env</c> argument, or <c>null</c> when there
  /// is none.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <c>--env</c> is given without a value.
  /// </exception>
  public static string? FromArgs(IReadOnlyList<string> args)
  {
    ArgumentNullException.ThrowIfNull(args);
    string? found = null;
    for (var i = 0; i < args.Count; i++)
    {
      string? value;
      if (args[i] == Flag)
      {
        value = i + 1 < args.Count ? args[++i] : null;
      }
      else if (args[i].StartsWith(Flag + "=", StringComparison.Ordinal))
      {
        value = args[i][(Flag.Length + 1)..];
      }
      else
      {
        continue;
      }
      if (string.IsNullOrWhiteSpace(value))
        throw new ArgumentException($"{Flag} requires a value (the environment name).");
      found = value.Trim();
    }
    return found;
  }
}
