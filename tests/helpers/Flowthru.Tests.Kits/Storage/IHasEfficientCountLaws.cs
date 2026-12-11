using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="IHasEfficientCount"/> adapter must satisfy:
/// the count is the number of rows the adapter loads (what its item shows,
/// not what its store holds), and an empty store counts zero.
/// </summary>
/// <remarks>
/// A subclass returns a fresh adapter over empty storage from
/// <see cref="CreateAdapter"/>, a value to save, and how to count a loaded
/// value. An adapter that reads only part of its store (a filtered query)
/// should save rows its view hides, so the law checks the count follows the
/// view; when such an adapter is read-only, <see cref="CreateWriter"/> writes
/// the same store.
/// </remarks>
/// <typeparam name="T">The container type the adapter loads and saves.</typeparam>
[LawsFor(typeof(IHasEfficientCount))]
public abstract class IHasEfficientCountLaws<T>
{
  /// <summary>A fresh adapter over empty storage that counts efficiently.</summary>
  protected abstract IStorageAdapter<T> CreateAdapter();

  /// <summary>
  /// A writable adapter over the storage <see cref="CreateAdapter"/>'s adapter
  /// reads, for an adapter that is a read-only view; <c>null</c> (the
  /// default) saves through the adapter itself.
  /// </summary>
  protected virtual IStorageAdapter<T>? CreateWriter() => null;

  /// <summary>A value to save, with more than one row.</summary>
  protected abstract T SampleData { get; }

  /// <summary>The number of rows in a loaded value.</summary>
  protected abstract int CountOf(T value);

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

  private static IHasEfficientCount Counter(IStorageAdapter<T> adapter)
  {
    Assert.That(adapter, Is.InstanceOf<IHasEfficientCount>());
    return (IHasEfficientCount)adapter;
  }

  /// <summary>After a save, the count is the number of rows the adapter loads.</summary>
  [Test]
  public async Task CountIsTheLoadedRowCountLaw()
  {
    var adapter = CreateAdapter();
    await Ok((CreateWriter() ?? adapter).Save(SampleData));

    var count = await Ok(Counter(adapter).GetCountAsync());

    Assert.That(count, Is.GreaterThan(0), "A saved value with rows must count them.");
    Assert.That(count, Is.EqualTo(CountOf(await Ok(adapter.Load()))));
  }

  /// <summary>An empty store counts zero, rather than failing.</summary>
  [Test]
  public async Task AnEmptyStoreCountsZeroLaw()
  {
    var adapter = CreateAdapter();

    Assert.That(await Ok(Counter(adapter).GetCountAsync()), Is.Zero);
  }
}
