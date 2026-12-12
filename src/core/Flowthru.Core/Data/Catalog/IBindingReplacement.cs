namespace Flowthru.Data.Catalog;

/// <summary>
/// A binding that stands in for an item's own <c>.Bind</c>, for an item of
/// whatever type the catalog declares (see
/// <see cref="CatalogAbstract.ReplaceBinding"/>).
/// </summary>
internal interface IBindingReplacement
{
  /// <summary>The binding description for an item of type <typeparamref name="T"/>.</summary>
  IBinding<T> For<T>()
    where T : notnull;
}

/// <summary>Replacements FUnit uses: a fixture file, or memory.</summary>
internal static class BindingReplacement
{
  /// <summary>Bind the item to <paramref name="fixture"/>.</summary>
  internal static IBindingReplacement To(FixtureAttribute fixture) => new Fixture(fixture);

  /// <summary>Bind the item in memory.</summary>
  internal static IBindingReplacement InMemory { get; } = new Memory();

  private sealed class Fixture(FixtureAttribute fixture) : IBindingReplacement
  {
    public IBinding<T> For<T>()
      where T : notnull => fixture.CreateBinding<T>();
  }

  private sealed class Memory : IBindingReplacement
  {
    public IBinding<T> For<T>()
      where T : notnull => BindingBuilder<T>.Instance.Memory();
  }
}
