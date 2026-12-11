namespace Flowthru.Data.Catalog;

/// <summary>
/// What an item's declaration says beyond its checks and binding: whether it
/// has a staging item (<c>.Staged()</c>) and whether it is transient
/// (<c>.Transient()</c>). Neither varies by environment.
/// </summary>
/// <typeparam name="T">The item's container type.</typeparam>
internal sealed record DeclaredTraits<T>(StagingDeclaration<T>? Staging, bool Transient)
  where T : notnull
{
  public static DeclaredTraits<T> None { get; } = new(null, false);
}

/// <summary>How an item's staging item is bound.</summary>
/// <typeparam name="T">The item's container type.</typeparam>
internal abstract record StagingDeclaration<T>
  where T : notnull
{
  private StagingDeclaration() { }

  /// <summary>
  /// <c>.Staged()</c>: derived from the item's own binding in the selected
  /// environment (<see cref="IStageableBinding{TSelf}"/>).
  /// </summary>
  public sealed record Derived : StagingDeclaration<T>;

  /// <summary><c>.Staged(b =&gt; …)</c>: the binding the Catalog Developer gave.</summary>
  public sealed record Explicit(Func<BindingBuilder<T>, IBinding<T>> Bind) : StagingDeclaration<T>;
}
