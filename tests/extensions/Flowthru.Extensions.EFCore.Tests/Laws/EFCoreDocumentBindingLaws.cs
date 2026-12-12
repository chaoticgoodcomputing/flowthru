using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a JSON document on
/// <see cref="EFCoreDocumentMedium{TContext}"/>, over a SQLite file whose state
/// table exists: its configuration key (<c>Key</c>) is declared, and a
/// document round-trips.
/// </summary>
[LawsSubject(typeof(EFCoreDocumentMedium<>))]
[TestFixture]
public class EFCoreDocumentBindingLaws : IBindingLaws<EFCoreDocumentBindingLaws.Row>
{
  public sealed record Row(int Id) : IStructuredSerializable;

  private SqliteFile _file = null!;

  [SetUp]
  public void CreateFile()
  {
    _file = new SqliteFile();
    DocumentStores.Provisioned(_file);
  }

  [TearDown]
  public void RemoveFile() => _file.Dispose();

  protected override BindingContext Context =>
    new BindingContext(
      services: new ServiceCollection()
        .AddSingleton(_file.Factory<StateDbContext>(o => new StateDbContext(o)))
        .BuildServiceProvider()
    ).ForItem("Metadata");

  protected override IBinding<Row> CreateBinding() =>
    Item.Of<Row>("Metadata")
      .Bind(b => b.Json().Using<StateDbContext>().EFCoreDocument("metadata"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["Key"] = "other" };

  protected override IEnumerable<Row> SampleValues() => [new Row(7)];
}
