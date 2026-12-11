using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Prelude;

/// <summary>
/// Laws every <see cref="IFlowResource"/> must satisfy: the engine acquires
/// it, runs the flow, and releases it with the body's failure, if any. Each
/// of those succeeds as a value, release after a failed body included, and a
/// resource the host holds across runs can be acquired again once released.
/// </summary>
/// <remarks>
/// This kit is about the type-erased resource the engine brackets a run
/// with; <see cref="FlowResourceLaws{TBackend, TScope}"/> is about the
/// backends ephemeral resources are made from.
/// </remarks>
[LawsFor(typeof(IFlowResource))]
public abstract class IFlowResourceLaws
{
  /// <summary>A fresh resource.</summary>
  protected abstract IFlowResource CreateResource();

  /// <summary>Acquiring, then releasing after a successful body, succeeds.</summary>
  [Test]
  public async Task AcquireThenReleaseSucceedsLaw() =>
    await FlowResourceBrackets.AcquireThenRelease(CreateResource(), bodyError: null);

  /// <summary>Releasing after a failed body succeeds; the failure is the body's, not the release's.</summary>
  [Test]
  public async Task ReleaseAfterAFailedBodySucceedsLaw() =>
    await FlowResourceBrackets.AcquireThenRelease(
      CreateResource(),
      bodyError: FlowResourceBrackets.BodyFailure
    );

  /// <summary>Once released, the same resource can be acquired and released again.</summary>
  [Test]
  public async Task AResourceCanBeAcquiredAgainAfterReleaseLaw()
  {
    var resource = CreateResource();

    await FlowResourceBrackets.AcquireThenRelease(resource, bodyError: null);
    await FlowResourceBrackets.AcquireThenRelease(resource, bodyError: null);
  }
}

/// <summary>
/// Laws every <see cref="IFlowResourceProvider"/> must satisfy: it either
/// always has a resource for the run or never does, and the resource it
/// hands out brackets a run as <see cref="IFlowResourceLaws"/> requires.
/// </summary>
[LawsFor(typeof(IFlowResourceProvider))]
public abstract class IFlowResourceProviderLaws
{
  /// <summary>A fresh provider.</summary>
  protected abstract IFlowResourceProvider CreateProvider();

  /// <summary>
  /// Whether the provider is expected to have a resource for the run; the
  /// laws hold the provider to it.
  /// </summary>
  protected abstract bool HasResource { get; }

  /// <summary>
  /// <see cref="IFlowResourceProvider.FlowResource"/> is there or not as
  /// expected, and stays so when read again.
  /// </summary>
  [Test]
  public void TheResourceIsThereOrNotConsistentlyLaw()
  {
    var provider = CreateProvider();

    Assert.That(provider.FlowResource is not null, Is.EqualTo(HasResource));
    Assert.That(provider.FlowResource is not null, Is.EqualTo(HasResource));
  }

  /// <summary>The provided resource brackets a run, after a failed body too.</summary>
  [Test]
  public async Task TheResourceBracketsARunLaw()
  {
    var provider = CreateProvider();
    if (provider.FlowResource is not { } resource)
    {
      Assert.Pass("This provider has no resource.");
      return;
    }

    await FlowResourceBrackets.AcquireThenRelease(resource, bodyError: null);
    await FlowResourceBrackets.AcquireThenRelease(
      provider.FlowResource!,
      bodyError: FlowResourceBrackets.BodyFailure
    );
  }
}

/// <summary>What the resource kits run: acquire, then release.</summary>
internal static class FlowResourceBrackets
{
  /// <summary>The failure the laws hand a release as the body's.</summary>
  public static RuntimeError BodyFailure { get; } =
    new RuntimeError.External(
      "kit body",
      new InvalidOperationException("the kit's flow body failed")
    );

  /// <summary>Acquire <paramref name="resource"/>, then release it with <paramref name="bodyError"/>.</summary>
  public static async Task AcquireThenRelease(IFlowResource resource, RuntimeError? bodyError)
  {
    var acquired = await resource.AcquireUntyped().Run();
    Assert.That(
      acquired,
      Is.InstanceOf<EffResult<object?>.Success>(),
      () => $"acquire: {acquired}"
    );
    var scope = ((EffResult<object?>.Success)acquired).Value;

    var released = await resource.ReleaseUntyped(scope, bodyError).Run();
    Assert.That(
      released,
      Is.InstanceOf<EffResult<FlowUnit>.Success>(),
      () => $"release: {released}"
    );
  }
}
