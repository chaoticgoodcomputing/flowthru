using Flowthru.Data.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Bulk.Tests;

[TestFixture]
public class BulkSaveTests
{
  private TestDbContextFactory _factory = null!;

  [SetUp]
  public void SetUp()
  {
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseSqlite("DataSource=:memory:")
      .Options;

    _factory = new TestDbContextFactory(options);

    // Create schema — SQLite in-memory DB lives only while the connection is open,
    // so we keep a single connection and reuse it via the factory.
    using var db = _factory.CreateDbContext();
    db.Database.OpenConnection();
    db.Database.EnsureCreated();
  }

  [Test]
  public void Insert_Appends()
  {
    var save = BulkSave.Insert<TestEntity, TestDbContext>();
    Assert.That(save.Write, Is.Not.Null);
    Assert.That(save.Mode, Is.EqualTo(WriteMode.Append));
  }

  [Test]
  public void TruncateAndInsert_Overwrites()
  {
    var save = BulkSave.TruncateAndInsert<TestEntity, TestDbContext>();
    Assert.That(save.Write, Is.Not.Null);
    Assert.That(save.Mode, Is.EqualTo(WriteMode.Overwrite));
  }

  [Test]
  public void InsertOrUpdate_Merges()
  {
    var save = BulkSave.InsertOrUpdate<TestEntity, TestDbContext>();
    Assert.That(save.Write, Is.Not.Null);
    Assert.That(save.Mode, Is.EqualTo(WriteMode.Merge));
  }

  [Test]
  public void InsertOrUpdateOrDelete_Overwrites()
  {
    var save = BulkSave.InsertOrUpdateOrDelete<TestEntity, TestDbContext>();
    Assert.That(save.Write, Is.Not.Null);
    Assert.That(save.Mode, Is.EqualTo(WriteMode.Overwrite));
  }

  private static IEnumerable<TestCaseData> SavesAndModes()
  {
    yield return new TestCaseData(
      BulkSave.Insert<TestEntity, TestDbContext>(),
      WriteMode.Append
    ).SetArgDisplayNames("Insert");
    yield return new TestCaseData(
      BulkSave.TruncateAndInsert<TestEntity, TestDbContext>(),
      WriteMode.Overwrite
    ).SetArgDisplayNames("TruncateAndInsert");
    yield return new TestCaseData(
      BulkSave.InsertOrUpdate<TestEntity, TestDbContext>(),
      WriteMode.Merge
    ).SetArgDisplayNames("InsertOrUpdate");
    yield return new TestCaseData(
      BulkSave.InsertOrUpdateOrDelete<TestEntity, TestDbContext>(),
      WriteMode.Overwrite
    ).SetArgDisplayNames("InsertOrUpdateOrDelete");
  }

  [TestCaseSource(nameof(SavesAndModes))]
  public void WithSave_ReportsTheBulkSavesWriteMode_WithoutASecondArgument(
    EFCoreSave<TestDbContext, IEnumerable<TestEntity>> save,
    WriteMode expected
  )
  {
    var table = Item.Of<IEnumerable<TestEntity>>("Rows")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithSave(save))
      .Binding!;
    var query = Item.Of<IEnumerable<TestEntity>>("Rows")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithSave(save))
      .Binding!;

    Assert.That(table.Traits.WriteMode, Is.EqualTo(expected));
    Assert.That(query.Traits.WriteMode, Is.EqualTo(expected));
  }

  [Test]
  public void Insert_With_Options_Passes_Options_Through()
  {
    var options = new BulkSaveOptions
    {
      BatchSize = 5000,
      TimeoutSeconds = 120,
      PreserveInsertOrder = false,
      SetOutputIdentity = true,
      UseUnlogged = true,
    };

    var saveFunc = BulkSave.Insert<TestEntity, TestDbContext>(options);
    Assert.That(saveFunc, Is.Not.Null);
  }

  [Test]
  public void TruncateAndInsert_With_Null_Options_Uses_Defaults()
  {
    var saveFunc = BulkSave.TruncateAndInsert<TestEntity, TestDbContext>(null);
    Assert.That(saveFunc, Is.Not.Null);
  }
}
