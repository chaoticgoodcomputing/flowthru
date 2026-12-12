using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>Builds the EF Core document store the way a host does: from its medium half.</summary>
internal static class DocumentStores
{
  public static IStorageMedium Over<TContext>(
    IDbContextFactory<TContext> factory,
    string key = "metadata"
  )
    where TContext : DbContext
  {
    var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
    return new EFCoreDocumentMedium<TContext>(key).CreateMedium(
      new BindingContext(services: services)
    );
  }

  /// <summary>A store over <paramref name="file"/> whose state table exists.</summary>
  public static IStorageMedium Provisioned(SqliteFile file, string key = "metadata")
  {
    var store = Over(file.Factory<StateDbContext>(o => new StateDbContext(o)), key);
    var provisioned = ((ISupportsProvisioning)store).Provision().Run().GetAwaiter().GetResult();
    Assert.That(provisioned, Is.InstanceOf<EffResult<ProvisionResult>.Success>(), $"{provisioned}");
    return store;
  }
}

/// <summary>
/// Runs <see cref="ISupportsStateLockLaws"/> against the EF Core document
/// store on SQLite: concurrent creators and replacers of one lock record,
/// each through its own context, and exactly one wins.
/// </summary>
[LawsSubject(typeof(ProvisionedEFCoreDocumentStore))]
public class EFCoreDocumentStoreStateLockLaws : ISupportsStateLockLaws
{
  private readonly List<SqliteFile> _files = [];

  protected override Func<ISupportsStateLock> NewStore()
  {
    var file = new SqliteFile();
    _files.Add(file);
    DocumentStores.Provisioned(file);
    var factory = file.Factory<StateDbContext>(o => new StateDbContext(o));
    return () => (ISupportsStateLock)DocumentStores.Over(factory);
  }

  [TearDown]
  public void RemoveFiles()
  {
    foreach (var file in _files)
      file.Dispose();
    _files.Clear();
  }
}

/// <summary>Runs <see cref="IStorageMediumLaws"/> against the EF Core document store on SQLite.</summary>
[LawsSubject(typeof(ProvisionedEFCoreDocumentStore))]
[TestFixture]
public class EFCoreDocumentStoreMediumLaws : IStorageMediumLaws
{
  private readonly List<SqliteFile> _files = [];

  protected override IStorageMedium CreateMedium()
  {
    var file = new SqliteFile();
    _files.Add(file);
    return DocumentStores.Provisioned(file);
  }

  [TearDown]
  public void RemoveFiles()
  {
    foreach (var file in _files)
      file.Dispose();
    _files.Clear();
  }
}

/// <summary>
/// Runs <see cref="ISupportsStateStoreCheckLaws"/> against the EF Core
/// document store: a context that maps the state table can keep state, one
/// that doesn't can't. Neither touches the database.
/// </summary>
[LawsSubject(typeof(ProvisionedEFCoreDocumentStore))]
public class EFCoreDocumentStoreCheckLaws : ISupportsStateStoreCheckLaws
{
  private readonly SqliteFile _file = new();

  protected override ISupportsStateStoreCheck Usable() =>
    (ISupportsStateStoreCheck)
      DocumentStores.Over(_file.Factory<StateDbContext>(o => new StateDbContext(o)));

  protected override ISupportsStateStoreCheck Unusable() =>
    (ISupportsStateStoreCheck)
      DocumentStores.Over(_file.Factory<StatelessDbContext>(o => new StatelessDbContext(o)));

  [OneTimeTearDown]
  public void RemoveFile() => _file.Dispose();
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against the EF Core document
/// store on SQLite, whose context has no migrations, so Flowthru creates the
/// state table. SQLite has no namespace Flowthru can own.
/// </summary>
[LawsSubject(typeof(ProvisionedEFCoreDocumentStore))]
[TestFixture]
public class EFCoreDocumentStoreProvisioningLaws : ISupportsProvisioningLaws
{
  private readonly List<SqliteFile> _files = [];

  protected override Task<ISupportsProvisioning> CreateUnprovisioned()
  {
    var file = new SqliteFile();
    _files.Add(file);
    return Task.FromResult(
      (ISupportsProvisioning)
        DocumentStores.Over(file.Factory<StateDbContext>(o => new StateDbContext(o)))
    );
  }

  [TearDown]
  public void RemoveFiles()
  {
    foreach (var file in _files)
      file.Dispose();
    _files.Clear();
  }
}

/// <summary>
/// The EF Core document store over a context whose migrations create the
/// state table (<see cref="MigratedStateDbContext"/>): Flowthru leaves the
/// table to them, so the store doesn't provision. The laws stand in for
/// applying the migrations by creating the context's schema.
/// </summary>
internal static class MigratedDocumentStores
{
  public static IStorageMedium Over(SqliteFile file)
  {
    var factory = file.Factory<MigratedStateDbContext>(o => new MigratedStateDbContext(o));
    using (var context = factory.CreateDbContext())
      context.Database.EnsureCreated();
    var store = DocumentStores.Over(factory);
    Assert.That(store, Is.Not.InstanceOf<ISupportsProvisioning>(), "The migrations own the table.");
    return store;
  }
}

/// <summary>
/// Runs <see cref="IStorageMediumLaws"/> against the EF Core document store
/// whose state table the context's migrations create.
/// </summary>
[LawsSubject(typeof(EFCoreDocumentStore))]
[TestFixture]
public class EFCoreMigratedDocumentStoreMediumLaws : IStorageMediumLaws
{
  private readonly List<SqliteFile> _files = [];

  protected override IStorageMedium CreateMedium()
  {
    var file = new SqliteFile();
    _files.Add(file);
    return MigratedDocumentStores.Over(file);
  }

  [TearDown]
  public void RemoveFiles()
  {
    foreach (var file in _files)
      file.Dispose();
    _files.Clear();
  }
}

/// <summary>
/// Runs <see cref="ISupportsStateLockLaws"/> against the EF Core document
/// store whose state table the context's migrations create.
/// </summary>
[LawsSubject(typeof(EFCoreDocumentStore))]
public class EFCoreMigratedDocumentStoreStateLockLaws : ISupportsStateLockLaws
{
  private readonly List<SqliteFile> _files = [];

  protected override Func<ISupportsStateLock> NewStore()
  {
    var file = new SqliteFile();
    _files.Add(file);
    MigratedDocumentStores.Over(file);
    var factory = file.Factory<MigratedStateDbContext>(o => new MigratedStateDbContext(o));
    return () => (ISupportsStateLock)DocumentStores.Over(factory);
  }

  [TearDown]
  public void RemoveFiles()
  {
    foreach (var file in _files)
      file.Dispose();
    _files.Clear();
  }
}

/// <summary>
/// Runs <see cref="ISupportsStateStoreCheckLaws"/> against the EF Core
/// document store when migrations own the state table: a context whose
/// migrations create it can keep state, one whose migrations predate it
/// can't. Neither touches the database.
/// </summary>
[LawsSubject(typeof(EFCoreDocumentStore))]
public class EFCoreMigratedDocumentStoreCheckLaws : ISupportsStateStoreCheckLaws
{
  private readonly SqliteFile _file = new();

  protected override ISupportsStateStoreCheck Usable() =>
    (ISupportsStateStoreCheck)
      DocumentStores.Over(
        _file.Factory<MigratedStateDbContext>(o => new MigratedStateDbContext(o))
      );

  protected override ISupportsStateStoreCheck Unusable() =>
    (ISupportsStateStoreCheck)
      DocumentStores.Over(
        _file.Factory<UnmigratedStateDbContext>(o => new UnmigratedStateDbContext(o))
      );

  [OneTimeTearDown]
  public void RemoveFile() => _file.Dispose();
}
