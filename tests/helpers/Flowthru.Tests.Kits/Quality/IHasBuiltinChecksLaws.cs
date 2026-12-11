using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Quality;

/// <summary>
/// Laws every <see cref="IHasBuiltinChecks"/> must satisfy: it reports the
/// built-in checks its declaration chose, a probe reports what it finds as a
/// value (no errors on well-formed stored data, an error when nothing is
/// stored), and a view reports its origin's built-ins and probes.
/// </summary>
/// <remarks>
/// <para>
/// A subclass builds the item with <see cref="CreateSubject"/> (declare
/// built-ins on its anchor, <c>.CheckExists()</c> and the like, so the
/// declaration law has something to compare) and stores well-formed data
/// for it with <see cref="StoreWellFormed"/>.
/// </para>
/// <para>
/// A view overrides <see cref="OriginOf"/>, and an item whose storage exists
/// before anything is stored overrides <see cref="StartsEmpty"/>.
/// </para>
/// </remarks>
[LawsFor(typeof(IHasBuiltinChecks))]
public abstract class IHasBuiltinChecksLaws
{
  /// <summary>Build the item under test over empty storage. Called once per law.</summary>
  protected abstract IHasBuiltinChecks CreateSubject();

  /// <summary>Store well-formed data where <paramref name="subject"/> probes.</summary>
  protected abstract Task StoreWellFormed(IHasBuiltinChecks subject);

  /// <summary>The labels of the built-ins <see cref="CreateSubject"/>'s declaration chose, in order.</summary>
  protected abstract IReadOnlyList<string> DeclaredBuiltins { get; }

  /// <summary>The item <paramref name="subject"/> is a view of, or <c>null</c>.</summary>
  protected virtual IHasBuiltinChecks? OriginOf(IHasBuiltinChecks subject) => null;

  /// <summary>The probes that find nothing wrong with well-formed stored data.</summary>
  protected virtual IReadOnlyList<BuiltinProbe> ProbesOnWellFormed =>
    [BuiltinProbe.Sample, BuiltinProbe.AllRows];

  /// <summary><c>false</c> when the storage exists before anything is stored.</summary>
  protected virtual bool StartsEmpty => true;

  private static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected the probe to run, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  /// <summary>An item's built-in checks are reported under its catalog label.</summary>
  [Test]
  public void LabelIsTheItemsLabelLaw()
  {
    var subject = CreateSubject();

    Assert.That(subject.Label, Is.Not.Null.And.Not.Empty);
    if (subject is IItem item)
      Assert.That(subject.Label, Is.EqualTo(item.Label));
  }

  /// <summary>
  /// <see cref="IHasBuiltinChecks.Builtins"/> are the ones declared, in
  /// declaration order, the same on every read. An item runs only what it
  /// declares.
  /// </summary>
  [Test]
  public void BuiltinsAreTheDeclaredOnesLaw()
  {
    var subject = CreateSubject();

    Assert.That(subject.Builtins.Select(b => b.Label), Is.EqualTo(DeclaredBuiltins));
    Assert.That(
      subject.Builtins.Select(b => (b.Label, b.At)),
      Is.EqualTo(subject.Builtins.Select(b => (b.Label, b.At)))
    );
  }

  /// <summary>Probing well-formed stored data finds no errors.</summary>
  [Test]
  public async Task ProbesOnWellFormedDataFindNoErrorsLaw()
  {
    var subject = CreateSubject();
    await StoreWellFormed(subject);

    foreach (var probe in ProbesOnWellFormed)
    {
      var run = await Ok(subject.RunBuiltinChecks(probe));
      Assert.That(run.Probe.Errors, Is.Empty, probe.ToString());
    }
  }

  /// <summary>
  /// Probing a sample when nothing is stored reports an error as a value:
  /// the probe ran and found the data missing.
  /// </summary>
  [Test]
  public async Task ASampleOfNothingStoredReportsAnErrorLaw()
  {
    if (!StartsEmpty)
      Assert.Pass("The storage exists before anything is stored.");

    var run = await Ok(CreateSubject().RunBuiltinChecks(BuiltinProbe.Sample));

    Assert.That(run.Probe.IsValid, Is.False);
  }

  /// <summary>
  /// A view reports its origin's built-ins, and its probes find what the
  /// origin's find: the engine judges the data the view stands for.
  /// </summary>
  [Test]
  public async Task AViewReportsItsOriginsBuiltinsLaw()
  {
    var subject = CreateSubject();
    if (OriginOf(subject) is not { } origin)
    {
      Assert.Pass("Not a view.");
      return;
    }
    await StoreWellFormed(subject);

    Assert.That(
      subject.Builtins.Select(b => (b.Label, b.At)),
      Is.EqualTo(origin.Builtins.Select(b => (b.Label, b.At)))
    );
    var viewRun = await Ok(subject.RunBuiltinChecks(BuiltinProbe.Sample));
    var originRun = await Ok(origin.RunBuiltinChecks(BuiltinProbe.Sample));
    Assert.That(viewRun.Probe.IsValid, Is.EqualTo(originRun.Probe.IsValid));
  }
}
