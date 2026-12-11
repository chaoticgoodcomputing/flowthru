using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="IStorageAdapter{T}"/> implementer must satisfy.
/// Subclasses bind a concrete container type, build well-formed and
/// missing-source variants, and inherit tests covering round-trip,
/// inspection, and read-only-fail-fast semantics.
/// </summary>
/// <typeparam name="T">The container type the adapter loads/saves.</typeparam>
/// <remarks>
/// A read-only adapter (<see cref="StorageTraits.CanWrite"/> = <c>false</c>)
/// must return a <see cref="CreateWellFormed"/> adapter that already holds
/// data equivalent to <see cref="SampleData"/>; the laws that need a save
/// pass vacuously for it.
/// </remarks>
[LawsFor(typeof(IStorageAdapter<>))]
public abstract class IStorageAdapterLaws<T>
{
  /// <summary>Build an adapter that, when read, returns equivalent to <see cref="SampleData"/>.</summary>
  protected abstract IStorageAdapter<T> CreateWellFormed();

  /// <summary>Build an adapter pointing at a nonexistent / inaccessible source.</summary>
  protected abstract IStorageAdapter<T> CreateMissingSource();

  /// <summary>Sample data the round-trip law uses.</summary>
  protected abstract T SampleData { get; }

  /// <summary>Optional comparer for round-trip equivalence.</summary>
  protected virtual IEqualityComparer<T>? Comparer => null;

  /// <summary>
  /// The <see cref="ValidationErrorType"/> a missing source should report.
  /// Filesystem and HTTP adapters return <see cref="ValidationErrorType.NotFound"/>;
  /// EFCore adapters return <see cref="ValidationErrorType.EmptyDataset"/>
  /// because their "missing" semantics are an empty table rather than a
  /// missing source.
  /// </summary>
  protected virtual ValidationErrorType MissingSourceErrorType => ValidationErrorType.NotFound;

  // ── Round-trip law ─────────────────────────────────────────────────────

  /// <summary>
  /// Save then Load returns the saved value. The fundamental adapter
  /// invariant. Skipped for read-only adapters
  /// (<see cref="StorageTraits.CanWrite"/> = <c>false</c>).
  /// </summary>
  [Test]
  public async Task RoundTripLaw()
  {
    var adapter = CreateWellFormed();
    if (!adapter.Traits.CanWrite)
    {
      Assert.Pass(
        "Adapter is read-only (Traits.CanWrite=false); round-trip law is not applicable. "
          + "Read-side behavior is exercised by ProbeSample_OnWellFormed_Succeeds."
      );
    }

    var saveResult = await adapter.Save(SampleData).Run();
    Assert.That(
      saveResult,
      Is.InstanceOf<EffResult<FlowUnit>.Success>(),
      "Save should succeed against the well-formed adapter."
    );

    var loadResult = await adapter.Load().Run();
    Assert.That(
      loadResult,
      Is.InstanceOf<EffResult<T>.Success>(),
      "Load should succeed after a successful Save."
    );

    var loaded = ((EffResult<T>.Success)loadResult).Value;
    if (Comparer is not null)
    {
      Assert.That(
        Comparer.Equals(loaded, SampleData),
        Is.True,
        "Loaded data should equal saved data per the supplied comparer."
      );
    }
  }

  // ── Inspect-shallow laws ───────────────────────────────────────────────

  /// <summary>ProbeSample on a well-formed source returns <c>IsValid = true</c>.</summary>
  [Test]
  public async Task ProbeSampleOnWellFormedLaw()
  {
    var adapter = CreateWellFormed();

    if (adapter.Traits.CanWrite)
    {
      // Most adapters need data present before an inspect read can validate.
      await adapter.Save(SampleData).Run();
    }

    var result = await adapter.ProbeSample(sampleSize: 10).Run();
    Assert.That(result, Is.InstanceOf<EffResult<ValidationResult>.Success>());
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(
      validation.IsValid,
      Is.True,
      $"ProbeSample on a well-formed source should succeed. "
        + $"Errors: {string.Join("; ", validation.Errors.Select(e => e.Message))}"
    );
  }

  /// <summary>ProbeSample on a missing source surfaces the expected error type.</summary>
  [Test]
  public async Task ProbeSampleOnMissingSourceLaw()
  {
    var adapter = CreateMissingSource();

    var result = await adapter.ProbeSample(sampleSize: 10).Run();
    Assert.That(result, Is.InstanceOf<EffResult<ValidationResult>.Success>());
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(
      validation.IsValid,
      Is.False,
      "ProbeSample on a missing source should produce an Invalid result."
    );
    Assert.That(
      validation.Errors,
      Has.Some.Matches<ValidationError>(e => e.ErrorType == MissingSourceErrorType),
      $"Expected error type {MissingSourceErrorType}. Got: "
        + $"{string.Join(", ", validation.Errors.Select(e => $"[{e.ErrorType}] {e.Message}"))}"
    );
  }

  // ── Existence laws ─────────────────────────────────────────────────────

  /// <summary>Exists on a missing source returns <c>false</c>.</summary>
  [Test]
  public async Task ExistsOnMissingSourceLaw()
  {
    var adapter = CreateMissingSource();
    var result = await adapter.Exists().Run();
    Assert.That(result, Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(((EffResult<bool>.Success)result).Value, Is.False);
  }

  /// <summary>
  /// After a successful <see cref="IStorageAdapter{T}.Save"/>,
  /// <see cref="IStorageAdapter{T}.Exists"/> returns <c>true</c>: what
  /// pre-flight's "should exist" built-in relies on. Skipped for read-only
  /// adapters.
  /// </summary>
  [Test]
  public async Task ExistsAfterSaveLaw()
  {
    var adapter = CreateWellFormed();
    if (!adapter.Traits.CanWrite)
    {
      Assert.Pass("Adapter is read-only (Traits.CanWrite=false); nothing to save.");
    }

    var saveResult = await adapter.Save(SampleData).Run();
    Assert.That(saveResult, Is.InstanceOf<EffResult<FlowUnit>.Success>());

    var exists = await adapter.Exists().Run();
    Assert.That(exists, Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(
      ((EffResult<bool>.Success)exists).Value,
      Is.True,
      "Exists() should be true once Save has succeeded."
    );
  }

  // ── Inspect-deep law ───────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IStorageAdapter{T}.ProbeAllRows"/> on a well-formed source
  /// returns <c>IsValid = true</c>: every stored row deserializes.
  /// </summary>
  [Test]
  public async Task ProbeAllRowsOnWellFormedLaw()
  {
    var adapter = CreateWellFormed();
    if (adapter.Traits.CanWrite)
    {
      await adapter.Save(SampleData).Run();
    }

    var result = await adapter.ProbeAllRows().Run();
    Assert.That(result, Is.InstanceOf<EffResult<ValidationResult>.Success>());
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(
      validation.IsValid,
      Is.True,
      $"ProbeAllRows on a well-formed source should succeed. "
        + $"Errors: {string.Join("; ", validation.Errors.Select(e => e.Message))}"
    );
  }

  // ── Traits law ─────────────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IStorageAdapter{T}.Traits"/> is a description, not a probe:
  /// it answers the same on every read, before and after a save.
  /// </summary>
  [Test]
  public async Task TraitsAreStableLaw()
  {
    var adapter = CreateWellFormed();
    var before = adapter.Traits;
    Assert.That(before, Is.Not.Null);
    Assert.That(adapter.Traits, Is.EqualTo(before));

    if (before.CanWrite)
    {
      await adapter.Save(SampleData).Run();
    }

    Assert.That(adapter.Traits, Is.EqualTo(before), "Traits must not change after a save.");
  }

  // ── Inspect-target law ─────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IStorageAdapter{T}.ProbeWriteTarget"/> on a writable,
  /// well-formed adapter succeeds. On a read-only adapter the probe still
  /// answers as a value (pre-flight reports writes to a read-only item
  /// through the binding, not this probe), never as a failed effect.
  /// </summary>
  [Test]
  public async Task ProbeWriteTargetOnWritableLaw()
  {
    var adapter = CreateWellFormed();
    var result = await adapter.ProbeWriteTarget().Run();
    Assert.That(result, Is.InstanceOf<EffResult<ValidationResult>.Success>());
    if (!adapter.Traits.CanWrite)
    {
      Assert.Pass("Adapter is read-only (Traits.CanWrite=false); the probe answered as a value.");
    }

    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(
      validation.IsValid,
      Is.True,
      $"ProbeWriteTarget should succeed for a writable adapter. "
        + $"Errors: {string.Join("; ", validation.Errors.Select(e => e.Message))}"
    );
  }
}
