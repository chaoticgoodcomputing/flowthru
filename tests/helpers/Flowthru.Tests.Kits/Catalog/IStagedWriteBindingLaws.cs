using System.Reflection;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IStagedWriteBinding{T}"/> must satisfy. Core stages
/// a step's write through it when the binding's medium half can hold a
/// stage: the staged write is over the binding's own data, readable before
/// it is visible, then published or discarded.
/// </summary>
/// <remarks>
/// A subclass builds a binding whose format half (or store) stages writes, on
/// a medium half that is an <see cref="IStagingMedium"/>, over empty storage.
/// The kit hands a format half a context carrying the binding's live medium,
/// as Core does; a binding that needs services overrides <see cref="Context"/>.
/// </remarks>
[LawsFor(typeof(IStagedWriteBinding<>))]
public abstract class IStagedWriteBindingLaws<T>
  where T : notnull
{
  /// <summary>A binding that stages writes, over empty storage.</summary>
  protected abstract IBinding<T> CreateBinding();

  /// <summary>The resolved context Core hands the binding.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Staged");

  /// <summary>The value already stored before a stage.</summary>
  protected abstract T Stored { get; }

  /// <summary>The value staged; differs from <see cref="Stored"/>.</summary>
  protected abstract T Staged { get; }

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

  private (IStorageAdapter<T> Adapter, ISupportsStagedWrite<T> Stager) Create()
  {
    var binding = CreateBinding();
    var halves = binding as IBinding<T, object, object>;
    Assert.That(halves, Is.Not.Null, "A staged write binding is one half of a binding.");
    Assert.That(halves!.FormatPart, Is.InstanceOf<IStagedWriteBinding<T>>());
    Assert.That(
      halves.MediumPart,
      Is.InstanceOf<IStagingMedium>(),
      "Core stages only on a medium half that can hold the stage."
    );
    var context = Context;
    var live = LiveMedium(halves.MediumPart, context) is { } medium
      ? context.WithMedium(medium)
      : context;
    var stager = ((IStagedWriteBinding<T>)halves.FormatPart).CreateStagedWrite(live);
    Assert.That(stager, Is.Not.Null);
    return (binding.CreateAdapter(context), stager);
  }

  /// <summary>The live medium a <see cref="Medium{TSelf}"/> half builds; <c>null</c> for a store.</summary>
  private static IStorageMedium? LiveMedium(object mediumHalf, BindingContext context)
  {
    for (var t = mediumHalf.GetType(); t is not null; t = t.BaseType)
    {
      if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(Medium<>))
        continue;
      try
      {
        return (IStorageMedium?)
          t.GetMethod(nameof(Medium<LocalMedium>.CreateMedium))!.Invoke(mediumHalf, [context]);
      }
      catch (TargetInvocationException e) when (e.InnerException is not null)
      {
        throw e.InnerException;
      }
    }
    return null;
  }

  /// <summary>The staged write it builds can stage.</summary>
  [Test]
  public void CanStageLaw()
  {
    var (_, stager) = Create();

    Assert.That(stager.CanStage, Is.True);
  }

  /// <summary>A staged write reads back, while the binding still reads the stored data.</summary>
  [Test]
  public async Task StagedWriteIsReadableButNotVisibleLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));

    var staged = await Ok(stager.Stage(Staged));

    Assert.That(await Ok(staged.Load()), Is.EqualTo(Staged));
    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
    await Ok(staged.Discard());
  }

  /// <summary>Publishing makes the staged write the binding's data.</summary>
  [Test]
  public async Task PublishMakesTheStagedWriteTheBindingsDataLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var staged = await Ok(stager.Stage(Staged));

    await Ok(staged.Publish());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Staged));
  }

  /// <summary>Discarding leaves the binding's data as it was.</summary>
  [Test]
  public async Task DiscardLeavesTheBindingsDataLaw()
  {
    var (adapter, stager) = Create();
    await Ok(adapter.Save(Stored));
    var staged = await Ok(stager.Stage(Staged));

    await Ok(staged.Discard());

    Assert.That(await Ok(adapter.Load()), Is.EqualTo(Stored));
  }
}
