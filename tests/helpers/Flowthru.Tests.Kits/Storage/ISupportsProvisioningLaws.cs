using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsProvisioning"/> store must satisfy.
/// Provisioning only adds: a second <see cref="ISupportsProvisioning.Provision"/>
/// creates nothing. A store claims a namespace only when it has one Flowthru
/// can own, and the object ID it reports for a namespace it created is the
/// one <see cref="ISupportsProvisioning.IdentifyNamespace"/> returns. A drop
/// removes the namespace only while its object ID is the expected one, and
/// fails as an effect otherwise. Core relies on these to record what a run
/// created and to let <c>flowthru clean</c> drop only that.
/// </summary>
/// <remarks>
/// A subclass builds fresh, independent subjects with
/// <see cref="CreateUnprovisioned"/>: stores whose namespace (if they have
/// one) and table don't exist yet. A store with a namespace overrides
/// <see cref="RecreateNamespace"/> to drop and recreate it outside
/// Flowthru, so it comes back under the same name with another object ID.
/// The namespace laws pass vacuously for a store with no namespace.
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

  /// <summary>Provisioning only adds: a second provision creates nothing.</summary>
  [Test]
  public async Task ProvisionTwiceCreatesNothingTheSecondTimeLaw()
  {
    var subject = await CreateUnprovisioned();
    await Ok(subject.Provision());

    var again = await Ok(subject.Provision());

    Assert.That(again.CreatedNamespaceObjectId, Is.Null);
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
  /// Dropping with the namespace's object ID removes it; a store with no
  /// namespace refuses the drop as a failed effect.
  /// </summary>
  [Test]
  public async Task DropRemovesTheNamespaceLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Provisioned(subject);

    if (subject.Namespace is null)
    {
      Assert.That(
        await subject.DropNamespace("1").Run(),
        Is.InstanceOf<EffResult<FlowUnit>.Failure>()
      );
      return;
    }
    await Ok(subject.DropNamespace(created!));

    Assert.That(await Ok(subject.IdentifyNamespace()), Is.Null);
  }

  /// <summary>Dropping with another object ID fails and keeps the namespace.</summary>
  [Test]
  public async Task DropWithAnotherObjectIdRefusesAndKeepsTheNamespaceLaw()
  {
    var subject = await CreateUnprovisioned();
    var created = await Provisioned(subject);
    if (subject.Namespace is null)
    {
      Assert.Pass("This store has no namespace.");
    }

    var result = await subject.DropNamespace(created + "0").Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(await Ok(subject.IdentifyNamespace()), Is.EqualTo(created));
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
