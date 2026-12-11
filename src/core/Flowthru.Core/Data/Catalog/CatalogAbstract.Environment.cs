using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A catalog that runs in one of a closed set of environments
/// (<typeparamref name="TEnv"/>). Items that differ per environment declare
/// <c>.Bind((env, b) =&gt; env switch { … })</c>; the host selects the
/// environment by its case name before any item is declared.
/// </summary>
/// <remarks>
/// Inside a derived catalog, <c>Item.Of&lt;T&gt;(label)</c> resolves to the
/// protected <see cref="Item"/> property, which shadows the static
/// <see cref="Catalog.Item"/> class and gives anchors over
/// <typeparamref name="TEnv"/>.
/// </remarks>
/// <example>
/// <code>
/// public partial class Catalog : CatalogAbstract&lt;Deployment&gt;
/// {
///   public IItem&lt;IEnumerable&lt;PreprocessedCompanySchema&gt;&gt; PreprocessedCompanies =&gt;
///     Declare(Item.Of&lt;IEnumerable&lt;PreprocessedCompanySchema&gt;&gt;("PreprocessedCompanies")
///       .Bind((env, b) =&gt; env switch
///       {
///         Development =&gt; b.Parquet().AtPath("_02_Intermediate/preprocessed_companies.parquet"),
///         Staging or Production =&gt; b.Using&lt;SpaceflightsDbContext&gt;().EFCoreQuery(),
///       }));
/// }
///
/// // Program.cs: the CLI resolves --env and hands it to the host
/// await FlowthruCli.RunStandaloneAsync(args, (services, environment) =&gt;
///   services.AddFlowthru(flowthru =&gt;
///     flowthru.RegisterCatalog&lt;Catalog&gt;().SelectEnvironment(environment)));
/// </code>
/// </example>
/// <typeparam name="TEnv">The closed environment type.</typeparam>
public abstract class CatalogAbstract<TEnv> : CatalogAbstract, IEnvironmentCatalog
  where TEnv : IClosedEnvironment
{
  private TEnv? _environment;

  /// <inheritdoc cref="CatalogAbstract(string?)"/>
  protected CatalogAbstract(string? catalogLabel = null)
    : base(catalogLabel) { }

  /// <inheritdoc cref="CatalogAbstract(string?, IStorageMediumResolver?)"/>
  protected CatalogAbstract(string? catalogLabel, IStorageMediumResolver? resolver)
    : base(catalogLabel, resolver) { }

  /// <inheritdoc cref="CatalogAbstract(IStorageMediumResolver?)"/>
  protected CatalogAbstract(IStorageMediumResolver? resolver)
    : base(resolver) { }

  /// <summary>
  /// The item entry point for this catalog: <c>Item.Of&lt;T&gt;(label)</c>
  /// gives an <see cref="ItemAnchor{T, TEnv}"/> over
  /// <typeparamref name="TEnv"/>.
  /// </summary>
  protected static EnvironmentItem<TEnv> Item => EnvironmentItem<TEnv>.Instance;

  /// <summary>The selected environment, or <c>null</c> before selection.</summary>
  public TEnv? SelectedEnvironment => _environment;

  /// <inheritdoc/>
  public Type EnvironmentType => typeof(TEnv);

  /// <summary>
  /// The environment names this catalog accepts: the case type names of
  /// <typeparamref name="TEnv"/>, in declaration order.
  /// </summary>
  public static IReadOnlyList<string> EnvironmentNames { get; } =
    Cases().Select(c => c.Name).ToArray();

  IReadOnlyList<string> IEnvironmentCatalog.EnvironmentNames => EnvironmentNames;

  /// <summary>
  /// Select the environment whose case type name is <paramref name="name"/>
  /// (ignoring case). Must happen before any item is declared.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="name"/> matches no case, or an item was already declared.
  /// </exception>
  public void SelectEnvironment(string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    var match =
      Cases().FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
      ?? throw new InvalidOperationException(
        $"Catalog '{CatalogLabel}': environment '{name}' matches no case of "
          + $"{typeof(TEnv).Name}. Valid environments: {string.Join(", ", EnvironmentNames)}."
      );
    if (match.GetConstructor(Type.EmptyTypes) is null)
      throw new InvalidOperationException(
        $"Catalog '{CatalogLabel}': environment case {match.Name} needs a public "
          + "parameterless constructor; environment cases carry no dependencies."
      );
    SelectEnvironment((TEnv)Activator.CreateInstance(match)!);
  }

  /// <summary>
  /// Select <paramref name="environment"/>. Must happen before any item is
  /// declared, because items bind on first access.
  /// </summary>
  /// <exception cref="InvalidOperationException">An item was already declared.</exception>
  public void SelectEnvironment(TEnv environment)
  {
    ArgumentNullException.ThrowIfNull(environment);
    if (HasDeclaredItems)
      throw new InvalidOperationException(
        $"Catalog '{CatalogLabel}': select the environment before any item is "
          + "declared; items bind on first access."
      );
    _environment = environment;
  }

  private protected override object? SelectedEnvironmentValue => _environment;

  // Cases are nested in the environment type. Scanning only the
  // nested types keeps a type that fails to load elsewhere in the user's
  // assembly from breaking selection.
  private static IEnumerable<Type> Cases() =>
    typeof(TEnv)
      .GetNestedTypes(
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
      )
      .Where(t =>
        t != typeof(TEnv) && t.IsClass && !t.IsAbstract && typeof(TEnv).IsAssignableFrom(t)
      )
      .OrderBy(t => t.MetadataToken);
}

/// <summary>
/// A catalog that selects one of a closed set of environments; implemented by
/// <see cref="CatalogAbstract{TEnv}"/>. Lets the host select an environment
/// by name without knowing the environment type.
/// </summary>
public interface IEnvironmentCatalog
{
  /// <summary>The closed environment type.</summary>
  Type EnvironmentType { get; }

  /// <summary>The environment names the catalog accepts.</summary>
  IReadOnlyList<string> EnvironmentNames { get; }

  /// <summary>Select the environment whose case type name is <paramref name="name"/>.</summary>
  void SelectEnvironment(string name);
}
