namespace Flowthru.Data.Catalog;

/// <summary>
/// The environment type of a catalog that runs in one environment. The static
/// <see cref="Item.Of{T}(string)"/> entry point gives anchors this environment;
/// single-environment catalogs derive from plain <see cref="CatalogAbstract"/>.
/// </summary>
/// <remarks>
/// It is deliberately not a closed sum of environments, so the
/// environment-switching <c>Bind((env, b) => …)</c> overload doesn't apply to it.
/// </remarks>
public sealed record SingleEnvironment
{
  private SingleEnvironment() { }

  /// <summary>The one value of the single environment.</summary>
  public static SingleEnvironment Instance { get; } = new();
}

/// <summary>
/// Label-carrying base of <see cref="ItemAnchor{T, TEnv}"/>. It exists so the
/// legacy format chain (<c>Item.Of&lt;T&gt;(…).Csv().AtPath(…).Build()</c>),
/// whose extension methods take <c>ItemAnchor&lt;T&gt;</c>, keeps compiling
/// while catalogs move to <see cref="ItemAnchor{T, TEnv}.Bind"/>.
/// </summary>
/// <remarks>
/// The only concrete anchor is <see cref="ItemAnchor{T, TEnv}"/>; every chain
/// method returns that type, so the environment is never lost. This base
/// goes away with the legacy chain (ADR 0011).
/// </remarks>
public abstract class ItemAnchor<T>
  where T : notnull
{
  /// <summary>Catalog label for this item.</summary>
  public string Label { get; }

  private protected ItemAnchor(string label)
  {
    Label = label ?? throw new ArgumentNullException(nameof(label));
  }
}

/// <summary>
/// Typed item declaration returned by <see cref="Item.Of{T}(string)"/>: the
/// item's label, its container type <typeparamref name="T"/>, its environment
/// type <typeparamref name="TEnv"/>, and its binding. A catalog turns the
/// finished anchor into an <see cref="IItem{T}"/> with
/// <see cref="CatalogAbstract.Declare{T, TEnv}"/>.
/// </summary>
/// <remarks>
/// <para>
/// Anchors are immutable: each chain method returns a new anchor. One anchor
/// type carries the environment through the whole chain, so methods that add
/// checks or constraints can be followed by an environment-aware
/// <c>Bind</c> without losing <typeparamref name="TEnv"/> (ADR 0011).
/// </para>
/// <para>
/// An anchor with no <see cref="Binding"/> is bound in memory when declared.
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TEnv">
/// The catalog's environment type; <see cref="SingleEnvironment"/> for
/// single-environment catalogs.
/// </typeparam>
public sealed class ItemAnchor<T, TEnv> : ItemAnchor<T>
  where T : notnull
{
  internal ItemAnchor(
    string label,
    IBinding<T>? binding = null,
    Func<TEnv, BindingBuilder<T>, IBinding<T>>? environmentBinding = null
  )
    : base(label)
  {
    Binding = binding;
    EnvironmentBinding = environmentBinding;
  }

  /// <summary>
  /// The binding description this item declared with <see cref="Bind"/>, or
  /// <c>null</c> when it declared none (an implicit in-memory binding) or
  /// binds per environment (<see cref="BindsPerEnvironment"/>).
  /// </summary>
  public IBinding<T>? Binding { get; }

  /// <summary>
  /// The per-environment binding declared with
  /// <c>Bind((env, b) =&gt; …)</c>, if any.
  /// </summary>
  internal Func<TEnv, BindingBuilder<T>, IBinding<T>>? EnvironmentBinding { get; }

  /// <summary>
  /// <c>true</c> when the item declared its binding per environment with
  /// <c>Bind((env, b) =&gt; env switch { … })</c>.
  /// </summary>
  public bool BindsPerEnvironment => EnvironmentBinding is not null;

  /// <summary>
  /// The binding description this item has in <paramref name="environment"/>:
  /// the matching arm of a per-environment binding, otherwise
  /// <see cref="Binding"/>. Evaluating an arm performs no I/O and resolves no
  /// services, so every environment can be inspected without a host.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// The per-environment binding has no arm for <paramref name="environment"/>
  /// or returned <c>null</c>.
  /// </exception>
  public IBinding<T>? BindingFor(TEnv environment)
  {
    ArgumentNullException.ThrowIfNull(environment);
    if (EnvironmentBinding is null)
      return Binding;
    IBinding<T>? binding;
    try
    {
      binding = EnvironmentBinding(environment, BindingBuilder<T>.Instance);
    }
    catch (System.Runtime.CompilerServices.SwitchExpressionException ex)
    {
      throw new InvalidOperationException(
        $"Item '{Label}': the Bind switch has no arm for environment "
          + $"'{environment.GetType().Name}'.",
        ex
      );
    }
    return binding
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the Bind delegate returned null for environment "
          + $"'{environment.GetType().Name}'; return a binding description."
      );
  }

  /// <summary>
  /// Bind the item in every environment. The builder's members return
  /// binding descriptions (<c>b.Memory()</c>, <c>b.Csv().AtPath(…)</c>);
  /// nothing here performs I/O or resolves services.
  /// </summary>
  public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind)
  {
    if (bind is null)
      throw new ArgumentNullException(nameof(bind));
    var binding =
      bind(BindingBuilder<T>.Instance)
      ?? throw new InvalidOperationException(
        $"Item '{Label}': the Bind delegate returned null; return a binding description."
      );
    return new ItemAnchor<T, TEnv>(Label, binding);
  }
}

/// <summary>
/// Catalog-item entry point. <c>Item.Of&lt;T&gt;(label)</c> is the
/// single canonical entry — the type parameter expresses the
/// container shape (<c>IEnumerable&lt;TRow&gt;</c> for collections,
/// bare <c>T</c> for single values) which bindings dispatch on.
/// </summary>
/// <example>
/// <code>
/// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; Companies =&gt;
///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("Companies")
///     .Bind(b =&gt; b.Csv().AtPath("_01_Raw/Datasets/companies.csv")));
///
/// // An intermediate with no Bind lives in memory.
/// public IItem&lt;IEnumerable&lt;CompanySchema&gt;&gt; XTrain =&gt;
///   Declare(Item.Of&lt;IEnumerable&lt;CompanySchema&gt;&gt;("XTrain"));
/// </code>
/// </example>
public static partial class Item
{
  /// <summary>
  /// Begin a catalog-item declaration with a label, in a single-environment
  /// catalog. The type parameter <typeparamref name="T"/> declares the
  /// container type; bindings dispatch on its shape.
  /// </summary>
  public static ItemAnchor<T, SingleEnvironment> Of<T>(string label)
    where T : notnull => new(label);
}
