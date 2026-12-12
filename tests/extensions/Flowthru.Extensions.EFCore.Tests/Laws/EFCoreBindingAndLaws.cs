using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IAndLaws"/> against the EF Core table, query and entity
/// stores, which fill both halves themselves, and the document medium a file
/// format goes on.
/// </summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[LawsSubject(typeof(EFCoreDocumentMedium<>))]
[TestFixtureSource(nameof(Subjects))]
public class EFCoreBindingAndLaws(string subject) : IAndLaws
{
  private static readonly Dictionary<string, Func<object>> Factories =
    new()
    {
      ["EFCoreTableBinding"] = () =>
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
          .Binding!,
      ["EFCoreQueryBinding"] = () =>
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
          .Binding!,
      ["EFCoreDocumentMedium"] = () =>
        MediumHalf(
          Item.Of<string>("Metadata")
            .Bind(b => b.Text().Using<StateDbContext>().EFCoreDocument("metadata"))
            .Binding!
        ),
      ["EFCoreEntityBinding"] = () =>
        Item.Of<TestSingletonEntity>("Singleton")
          .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
          .Binding!,
    };

  public static IEnumerable<string> Subjects => Factories.Keys;

  protected override object CreateSubject() => Factories[subject]();
}
