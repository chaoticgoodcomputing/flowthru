using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Diagnostics;

/// <summary>
/// Laws every <see cref="IPostRunMetadataProvider"/> must satisfy: it has a
/// stable, named id; emitting is an effect that does nothing until run; and
/// it reports on any run, whether it succeeded, failed, was a dry run, was
/// refused before it started or ran nothing, failing as a
/// <see cref="RuntimeError.External"/> value.
/// </summary>
/// <remarks>
/// The runs are reported over a flow of in-memory items that hold nothing:
/// a provider that reads a run's outputs finds them missing, as after a
/// failed run, and still reports. A provider that writes artifacts writes
/// them under <see cref="MetadataProviderKit.Scratch"/>.
/// </remarks>
[LawsFor(typeof(IPostRunMetadataProvider))]
public abstract class IPostRunMetadataProviderLaws : MetadataProviderKit
{
  /// <summary>A fresh provider, writing any artifacts under <see cref="MetadataProviderKit.Scratch"/>.</summary>
  protected abstract IPostRunMetadataProvider CreateProvider();

  /// <summary>
  /// A provider whose emit fails (e.g. its output directory can't be made),
  /// or <c>null</c> when it has no way to fail.
  /// </summary>
  protected virtual IPostRunMetadataProvider? CreateFailingProvider() => null;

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
    _ = CreateProvider().Emit(After(new FlowResult([])));

    Assert.That(ScratchHoldsAnything, Is.False);
  }

  /// <summary>The provider reports on every kind of run.</summary>
  [TestCaseSource(nameof(Runs))]
  public async Task EmittingAfterAnyRunSucceedsLaw(FlowResult result) =>
    AssertSucceeded(await CreateProvider().Emit(After(result)).Run());

  /// <summary>Emitting again, by the same provider, succeeds: a host emits after every run.</summary>
  [Test]
  public async Task EmittingAgainSucceedsLaw()
  {
    var provider = CreateProvider();
    var results = Runs().Select(c => (FlowResult)c.Arguments[0]!).ToArray();

    AssertSucceeded(await provider.Emit(After(results[0])).Run());
    AssertSucceeded(await provider.Emit(After(results[1])).Run());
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

    var emitted = await failing.Emit(After(new FlowResult([]))).Run();

    Assert.That(emitted, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(
      ((EffResult<FlowUnit>.Failure)emitted).Error,
      Is.InstanceOf<RuntimeError.External>()
    );
  }

  private static FlowRunMetadataContext After(FlowResult result) =>
    new() { Static = Unsliced(), Result = result };

  private static void AssertSucceeded(EffResult<FlowUnit> emitted) =>
    Assert.That(emitted, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => $"{emitted}");
}
