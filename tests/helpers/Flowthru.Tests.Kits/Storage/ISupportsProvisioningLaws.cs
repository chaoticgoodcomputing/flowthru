using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsProvisioning"/> store must satisfy.
/// Provisioning only adds: a second <see cref="ISupportsProvisioning.Provision"/>
/// creates nothing. A store claims a namespace or a table only when it has
/// one Flowthru can own, and the object ID it reports for what it created is
/// the one it identifies it by. A drop removes a table or a namespace only
/// while its object ID is the expected one, never drops a namespace that
/// still holds something, and fails as an effect otherwise. Core relies on
/// these to record what a run created and to let <c>flowthru clean</c> drop
/// only that.
/// </summary>
/// <remarks>
/// A subclass builds fresh, independent subjects with
/// <see cref="CreateUnprovisioned"/>: stores whose namespace (if they have
/// one) and table don't exist yet. A store with a namespace overrides
/// <see cref="RecreateNamespace"/> to drop and recreate it outside
/// Flowthru, so it comes back under the same name with another object ID,
/// and <see cref="AddForeignTable"/> to create a table in it outside
/// Flowthru. The namespace laws pass vacuously for a store with no
/// namespace, and the table laws for one that reports no table.
/// </remarks>
[LawsFor(typeof(ISupportsProvisioning))]
public abstract class ISupportsProvisioningLaws
{
  /// <summary>A fresh subject whose namespace and table don't exist yet.</summary>
  protected abstract Task<ISupportsProvisioning> CreateUnprovisioned();

  /// <summary>
  /// Drop <paramref name="subject"/>'s namespace and create one under the
  /// same name, outside Flowthru. Returns <c>false</c> when the
  /// implementation has no namespace to recreate.
  /// </summary>
  protected virtual Task<bool> RecreateNamespace(ISupportsProvisioning subject) =>
    Task.FromResult(false);

  /// <summary>
  /// Create a table in <paramref name="subject"/>'s namespace outside
  /// Flowthru. Returns <c>false</c> when the implementation has no namespace
  /// to add one to.
  /// </summary>
  protected virtual Task<bool> AddForeignTable(ISupportsProvisioning subject) =>
    Task.FromResult(false);

  private static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  private static async Task<string?> Provisioned(ISupportsProvisioning subject) =>
    (await Ok(subject.Provision())).CreatedNamespaceObjectId;

  /// <summary>Drop every table <paramref name="created"/> lists, dependents first.</summary>
  private static async Task DropTables(ISupportsProvisioning subject, ProvisionResult created)
  {
    var pending = created.CreatedTables.ToList();
    while (pending.Count > 0)
    {
      var before = pending.Count;
      foreach (var table in pending.ToList())
      {
        if (
          await subject.DropTable(table.Table, table.ObjectId).Run() is EffResult<FlowUnit>.Success
        )
          pending.Remove(table);
      }
      Assert.That(pending, Has.Count.LessThan(before), "A created table can't be dropped.");
    }
  }

  /// <summary>Provisioning only adds: a second provision creates nothing.</summary>
  [Test]
  public async Task ProvisionTwiceCreatesNothingTheSecondTimeLaw()
  {
    var subject = await CreateUnprovisioned();
    await Ok(subject.Provision());

    var again = await Ok(subject.Provision());

    Assert.That(again.CreatedNamespaceObjectId, Is.Null);
    Assert.That(again.CreatedTables, Is.Empty);
  }

  /// <summary>
  /// A store claims a created namespace only when it has one, and the
  /// object ID it reports is the one it identifies the namespace by.
  /// </summary>
  [Test]
  public async Task ACreatedNamespaceIsTheOneIdentifiedLaw()
  {
    var subject = await CreateUnprovisioned();

    var created = await Provisioned(subject);

    if (subject.Namespace is null)
    {
      Assert.That(created, Is.Null, "A store with no namespace must not claim one.");
      Assert.That(await Ok(subject.IdentifyNamespace()), Is.Null);
      return;
    }
    Assert.That(created, Is.Not.Null, "CreateUnprovisioned's namespace must not exist yet.");
    Assert.That(await Ok(subject.IdentifyNamespace()), Is.EqualTo(created));
  }

  /// <summary>
  /// A store claims a created table only when it reports a table, the item's
  /// own table is among those it created, and each object ID it reports is
  /// the one it identifies the table by.
  /// </summary>
  [Test]
  public async Task CreatedTablesAreTheOnesIdentifiedLaw()
  {
    var subject = await CreateUnprovisioned();

    var created = await Ok(subject.Provision());

    if (subject.Table is null)
    {
      Assert.That(created.CreatedTables, Is.Empty, "A store with no table must not claim one.");
      return;
    }
    Assert.That(
      created.CreatedTables.Select(t => t.Table.Key),
      Does.Contain(subject.Table.Key),
      "CreateUnprovisioned's table must not exist yet."
    );
    foreach (var table in created.CreatedTables)
      Assert.That(await Ok(subject.IdentifyTable(table.Table)), Is.EqualTo(table.ObjectId));
  }

  /// <summary>A namespace lists the tables created in it, keyed as the tables are.</summary>
  [Test]
  public async Task ANamespaceListsTheTablesCreatedInItLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Ok(subject.Provision());
    if (subject.Namespace is null)
    {
      Assert.That(await Ok(subject.ListNamespace()), Is.Empty);
      return;
    }

    var listed = await Ok(subject.ListNamespace());

    Assert.That(
      listed.Select(o => o.Key),
      Is.SupersetOf(
        created
          .CreatedTables.Where(t => t.Table.Schema is not null)
          .Select(t => t.Table.Key)
          .ToList()
      )
    );
  }

  /// <summary>
  /// Dropping a table with its object ID removes it; with another, the drop
  /// fails and keeps it.
  /// </summary>
  [Test]
  public async Task DropTableRemovesOnlyTheRecordedTableLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Ok(subject.Provision());
    if (subject.Table is null)
    {
      Assert.Pass("This store reports no table.");
    }
    var own = created.CreatedTables.Single(t => t.Table.Key == subject.Table.Key);

    var refused = await subject.DropTable(own.Table, own.ObjectId + "0").Run();
    Assert.That(refused, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(await Ok(subject.IdentifyTable(own.Table)), Is.EqualTo(own.ObjectId));

    await DropTables(subject, created);

    Assert.That(await Ok(subject.IdentifyTable(own.Table)), Is.Null);
  }

  /// <summary>
  /// A namespace that still holds a table is never dropped, even with its
  /// object ID; once empty, dropping with its object ID removes it. A store
  /// with no namespace refuses the drop as a failed effect.
  /// </summary>
  [Test]
  public async Task DropRemovesTheNamespaceOnlyOnceEmptyLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Ok(subject.Provision());
    var id = created.CreatedNamespaceObjectId;

    if (subject.Namespace is null)
    {
      Assert.That(
        await subject.DropNamespace("1").Run(),
        Is.InstanceOf<EffResult<FlowUnit>.Failure>()
      );
      return;
    }
    if (created.CreatedTables.Count > 0)
    {
      Assert.That(
        await subject.DropNamespace(id!).Run(),
        Is.InstanceOf<EffResult<FlowUnit>.Failure>(),
        "A namespace holding a table is never dropped."
      );
      Assert.That(await Ok(subject.IdentifyNamespace()), Is.EqualTo(id));
      await DropTables(subject, created);
    }

    await Ok(subject.DropNamespace(id!));

    Assert.That(await Ok(subject.IdentifyNamespace()), Is.Null);
  }

  /// <summary>
  /// A table created outside Flowthru keeps its namespace: the drop fails and
  /// the namespace, and the table, stay.
  /// </summary>
  [Test]
  public async Task ATableCreatedOutsideFlowthruKeepsTheNamespaceLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Ok(subject.Provision());
    if (subject.Namespace is null || !await AddForeignTable(subject))
    {
      Assert.Pass("This store has no namespace to add a table to.");
    }
    await DropTables(subject, created);

    var result = await subject.DropNamespace(created.CreatedNamespaceObjectId!).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(
      await Ok(subject.IdentifyNamespace()),
      Is.EqualTo(created.CreatedNamespaceObjectId)
    );
    Assert.That(await Ok(subject.ListNamespace()), Is.Not.Empty);
  }

  /// <summary>Dropping with another object ID fails and keeps the namespace.</summary>
  [Test]
  public async Task DropWithAnotherObjectIdRefusesAndKeepsTheNamespaceLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Ok(subject.Provision());
    if (subject.Namespace is null)
    {
      Assert.Pass("This store has no namespace.");
    }
    await DropTables(subject, created);

    var result = await subject.DropNamespace(created.CreatedNamespaceObjectId + "0").Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(
      await Ok(subject.IdentifyNamespace()),
      Is.EqualTo(created.CreatedNamespaceObjectId)
    );
  }

  /// <summary>
  /// A namespace recreated under the same name has another object ID, so a
  /// drop with the old one fails and keeps it.
  /// </summary>
  [Test]
  public async Task DropRefusesANamespaceRecreatedUnderTheSameNameLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Provisioned(subject);
    if (subject.Namespace is null || !await RecreateNamespace(subject))
    {
      Assert.Pass("This store has no namespace to recreate.");
    }

    var recreated = await Ok(subject.IdentifyNamespace());
    var result = await subject.DropNamespace(created!).Run();

    Assert.That(recreated, Is.Not.Null.And.Not.EqualTo(created));
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(await Ok(subject.IdentifyNamespace()), Is.EqualTo(recreated));
  }
}
