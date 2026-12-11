using Flowthru.Diagnostics;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Diagnostics;

/// <summary>
/// Laws every <see cref="IMetadataProvider"/> must satisfy: it has a stable,
/// named id; emitting is an effect that does nothing until run; and it
/// describes any flow the host is about to run, whole, sliced or empty, as
/// often as asked, failing as a <see cref="RuntimeError.External"/> value.
/// </summary>
/// <remarks>
/// A provider that writes artifacts writes them under
/// <see cref="MetadataProviderKit.Scratch"/>.
/// </remarks>
[LawsFor(typeof(IMetadataProvider))]
public abstract class IMetadataProviderLaws : MetadataProviderKit
{
  /// <summary>A fresh provider, writing any artifacts under <see cref="MetadataProviderKit.Scratch"/>.</summary>
  protected abstract IMetadataProvider CreateProvider();

  /// <summary>
  /// A provider whose emit fails (e.g. its output directory can't be made),
  /// or <c>null</c> when it has no way to fail.
  /// </summary>
  protected virtual IMetadataProvider? CreateFailingProvider() => null;

  /// <summary>The provider id is named and the same on every instance.</summary>
  [Test]
  public void TheProviderIdIsNamedAndStableLaw()
  {
    var id = CreateProvider().ProviderId;

    Assert.That(id, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
    Assert.That(CreateProvider().ProviderId, Is.EqualTo(id));
  }

  /// <summary>Building the emit effect does nothing until it runs.</summary>
  [Test]
  public void EmittingIsLazyLaw()
  {
    _ = CreateProvider().Emit(Unsliced());

    Assert.That(ScratchHoldsAnything, Is.False);
  }

  /// <summary>Emitting for the whole flow succeeds.</summary>
  [Test]
  public async Task EmittingForAWholeFlowSucceedsLaw() =>
    AssertSucceeded(await CreateProvider().Emit(Unsliced()).Run());

  /// <summary>Emitting for a slice of the flow succeeds.</summary>
  [Test]
  public async Task EmittingForASliceSucceedsLaw() =>
    AssertSucceeded(await CreateProvider().Emit(Sliced()).Run());

  /// <summary>Emitting for a flow with no steps succeeds.</summary>
  [Test]
  public async Task EmittingForAnEmptyFlowSucceedsLaw() =>
    AssertSucceeded(await CreateProvider().Emit(EmptyFlow()).Run());

  /// <summary>Emitting again, by the same provider, succeeds: a host emits on every run.</summary>
  [Test]
  public async Task EmittingAgainSucceedsLaw()
  {
    var provider = CreateProvider();

    AssertSucceeded(await provider.Emit(Unsliced()).Run());
    AssertSucceeded(await provider.Emit(Sliced()).Run());
  }

  /// <summary>A failing emit returns a <see cref="RuntimeError.External"/>; it doesn't throw.</summary>
  [Test]
  public async Task AFailureIsAnExternalErrorLaw()
  {
    if (CreateFailingProvider() is not { } failing)
    {
      Assert.Pass("This provider has no way to fail.");
      return;
    }

    var emitted = await failing.Emit(Unsliced()).Run();

    Assert.That(emitted, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(
      ((EffResult<FlowUnit>.Failure)emitted).Error,
      Is.InstanceOf<RuntimeError.External>()
    );
  }

  private static void AssertSucceeded(EffResult<FlowUnit> emitted) =>
    Assert.That(emitted, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{emitted}");
}
