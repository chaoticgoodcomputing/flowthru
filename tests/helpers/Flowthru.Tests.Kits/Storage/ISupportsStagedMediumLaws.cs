using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Shared laws every <see cref="ISupportsStagedMedium"/> must satisfy: bytes
/// written to a staging location read back from it without changing the
/// medium, publishing replaces the medium's bytes, and discarding leaves them
/// as they were and removes the staging location.
/// </summary>
/// <remarks>
/// A subclass returns a fresh medium, with nothing stored, from
/// <see cref="CreateMedium"/>; it must also be an <see cref="IStorageMedium"/>.
/// </remarks>
[LawsFor(typeof(ISupportsStagedMedium))]
[LawsFor(typeof(IStagedMedium))]
public abstract class ISupportsStagedMediumLaws
{
  private static readonly byte[] Stored = [1, 2, 3];
  private static readonly byte[] Staged = [7, 8, 9, 10];

  /// <summary>A fresh medium with nothing stored.</summary>
  protected abstract ISupportsStagedMedium CreateMedium();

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

  private static Task<FlowUnit> Write(IStorageMedium medium, byte[] bytes) =>
    Ok(medium.WriteStream(new MemoryStream(bytes)));

  private static async Task<byte[]> Read(IStorageMedium medium)
  {
    await using var stream = await Ok(medium.ReadStream());
    using var copy = new MemoryStream();
    await stream.CopyToAsync(copy);
    return copy.ToArray();
  }

  private (IStorageMedium Medium, ISupportsStagedMedium Stager) Create()
  {
    var stager = CreateMedium();
    Assert.That(stager, Is.InstanceOf<IStorageMedium>());
    return ((IStorageMedium)stager, stager);
  }

  /// <summary>Staged bytes read back from the staging location; the medium is unchanged.</summary>
  [Test]
  public async Task StagedBytesAreReadableButNotVisibleLaw()
  {
    var (medium, stager) = Create();
    await Write(medium, Stored);
    var staged = await Ok(stager.Stage());

    await Write(staged.Medium, Staged);

    Assert.That(await Read(staged.Medium), Is.EqualTo(Staged));
    Assert.That(await Read(medium), Is.EqualTo(Stored));
    await Ok(staged.Discard());
  }

  /// <summary>Publishing replaces the medium's bytes with the staged ones.</summary>
  [Test]
  public async Task PublishReplacesTheMediumsBytesLaw()
  {
    var (medium, stager) = Create();
    await Write(medium, Stored);
    var staged = await Ok(stager.Stage());
    await Write(staged.Medium, Staged);

    await Ok(staged.Publish());

    Assert.That(await Read(medium), Is.EqualTo(Staged));
  }

  /// <summary>Publishing onto a medium with nothing stored creates it.</summary>
  [Test]
  public async Task PublishOntoAnEmptyMediumCreatesItLaw()
  {
    var (medium, stager) = Create();
    var staged = await Ok(stager.Stage());
    await Write(staged.Medium, Staged);

    await Ok(staged.Publish());

    Assert.That(await Ok(medium.Exists()), Is.True);
    Assert.That(await Read(medium), Is.EqualTo(Staged));
  }

  /// <summary>Discarding leaves the medium's bytes and removes the staging location.</summary>
  [Test]
  public async Task DiscardLeavesTheMediumsBytesLaw()
  {
    var (medium, stager) = Create();
    await Write(medium, Stored);
    var staged = await Ok(stager.Stage());
    await Write(staged.Medium, Staged);

    await Ok(staged.Discard());

    Assert.That(await Read(medium), Is.EqualTo(Stored));
    Assert.That(await Ok(staged.Medium.Exists()), Is.False);
  }
}
