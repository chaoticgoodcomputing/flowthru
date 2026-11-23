using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A binding description: where and how an item is stored, as inspectable
/// data. Returned by <see cref="BindingBuilder{T}"/> members inside
/// <see cref="ItemAnchor{T, TEnv}.Bind"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Core invariant (ADR 0011).</b> Constructing, inspecting, or
/// re-valuing a description performs no I/O and resolves no services. Only
/// <see cref="CreateAdapter"/> does, and Core calls it once, for the selected
/// environment's description, after configuration overrides and the data root
/// have been applied (<see cref="BindingContext.Resolve{T}"/>).
/// </para>
/// <para>
/// <b>Extension surface.</b> Format and store extensions add members to
/// <see cref="BindingBuilder{T}"/> that return their own
/// <see cref="IBinding{T}"/> records. Every value an operator may need to
/// repoint without a rebuild goes in <see cref="Values"/>, keyed by its
/// configuration key (see <see cref="BindingKeys"/>).
/// </para>
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
public interface IBinding<T>
  where T : notnull
{
  /// <summary>
  /// Canonical lowercase name of the format or store (<c>"memory"</c>,
  /// <c>"csv"</c>, …).
  /// </summary>
  string Format { get; }

  /// <summary>
  /// The description's configurable values, keyed by configuration key.
  /// <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> in configuration
  /// overrides the value of <c>&lt;Key&gt;</c>.
  /// </summary>
  IReadOnlyDictionary<string, string> Values { get; }

  /// <summary>
  /// A copy of this description with <paramref name="values"/> in place of
  /// <see cref="Values"/>. Unknown keys are ignored.
  /// </summary>
  IBinding<T> WithValues(IReadOnlyDictionary<string, string> values);

  /// <summary>
  /// The services <see cref="CreateAdapter"/> resolves from
  /// <see cref="BindingContext.Services"/>. A description built after
  /// <see cref="BindingBuilder{T}.Using{TService}"/> names its service here.
  /// Defaults to none.
  /// </summary>
  IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <summary>
  /// Build the live storage adapter for this (already resolved) description.
  /// The only member allowed to touch I/O or services.
  /// </summary>
  IStorageAdapter<T> CreateAdapter(BindingContext context);
}

/// <summary>
/// Configuration keys shared across binding descriptions.
/// </summary>
public static class BindingKeys
{
  /// <summary>
  /// A file or URI location. A relative value resolves against the data root
  /// registered with <c>UseDataRoot(…)</c>.
  /// </summary>
  public const string Path = "Path";
}

/// <summary>
/// The receiver of <see cref="ItemAnchor{T, TEnv}.Bind"/>'s delegate. Its
/// members, and the extension members format packages add to it, return
/// <see cref="IBinding{T}"/> descriptions.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed class BindingBuilder<T>
  where T : notnull
{
  internal static BindingBuilder<T> Instance { get; } = new();

  private BindingBuilder() { }

  /// <summary>Keep the item in process memory for the run.</summary>
  public MemoryBinding<T> Memory() => MemoryBinding<T>.Instance;

  /// <summary>
  /// Name the DI service a service-backed binding reads and writes through:
  /// <c>b.Using&lt;SpaceflightsDbContext&gt;().EFCoreQuery()</c>. The service
  /// is only resolved when the selected environment's description builds its
  /// adapter.
  /// </summary>
  /// <remarks>
  /// The service is named here rather than on the store member
  /// (<c>b.EFCoreQuery&lt;TContext&gt;()</c>) because a C# 14 extension
  /// member called with explicit type arguments must be given every type
  /// argument, including the row type (ADR 0011).
  /// </remarks>
  public ServiceBinding<T, TService> Using<TService>()
    where TService : class => ServiceBinding<T, TService>.Instance;
}

/// <summary>
/// The receiver for service-backed store extensions, returned by
/// <see cref="BindingBuilder{T}.Using{TService}"/>. Extension members on it
/// infer <typeparamref name="T"/> and <typeparamref name="TService"/> from the
/// receiver and return a description whose
/// <see cref="IBinding{T}.ServiceDependencies"/> names
/// <see cref="Dependency"/>.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
/// <typeparam name="TService">The DI service the binding uses.</typeparam>
public sealed class ServiceBinding<T, TService>
  where T : notnull
  where TService : class
{
  internal static ServiceBinding<T, TService> Instance { get; } = new();

  private ServiceBinding() { }

  /// <summary>The service type.</summary>
  public Type ServiceType => typeof(TService);

  /// <summary>The service as a dependency a description declares.</summary>
  public ServiceDependency Dependency => ServiceDependency.Of<TService>();
}

/// <summary>
/// In-memory binding: the value lives in process memory for the run. It is
/// also the binding of an item declared with no <c>.Bind</c>.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
public sealed record MemoryBinding<T> : IBinding<T>
  where T : notnull
{
  internal static MemoryBinding<T> Instance { get; } = new();

  private MemoryBinding() { }

  /// <inheritdoc/>
  public string Format => "memory";

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context) => new MemoryStorageAdapter<T>();
}
