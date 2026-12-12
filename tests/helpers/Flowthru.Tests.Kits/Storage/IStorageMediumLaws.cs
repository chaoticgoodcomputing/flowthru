using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every <see cref="IStorageMedium"/> implementer must satisfy.
/// Subclasses produce a fresh medium per test (with whatever isolation
/// they need — temp directory, in-memory backend, etc.) and inherit
/// tests covering existence semantics, write-then-read round-trip (a
/// shorter overwrite, an empty payload, a forward-only input, binary bytes),
/// a read of nothing failing as a value, target inspection, and the medium's
/// description (<see cref="IStorageMedium.Traits"/>, <see cref="IStorageMedium.ServiceDependencies"/>).
/// </summary>
/// <remarks>
/// <para>
/// Every writable medium keeps text: NUL-free UTF-8, which every text format
/// writes. A medium may refuse other bytes (a database column of text can't
/// hold a binary format's), but only as a failed write that leaves what it
/// held; it never hands back bytes it wasn't given. The laws that test
/// something else write text, and <see cref="BinaryPayloadIsKeptOrRefusedLaw"/>
/// tests the binary case.
/// </para>
/// <para>
/// A read-only medium (<see cref="StorageTraits.CanWrite"/> = <c>false</c>,
/// such as an HTTP endpoint) can't be given data through
/// <see cref="IStorageMedium.WriteStream"/>, so it overrides
/// <see cref="CreateMediumHolding"/> to seed its backend instead. Its write
/// must fail as a value and leave nothing behind; the write round-trip law
/// passes vacuously for it.
/// </para>
/// </remarks>
[LawsFor(typeof(IStorageMedium))]
public abstract class IStorageMediumLaws
{
  /// <summary>Build a fresh medium for one test case, holding no data. Each call should be independent.</summary>
  protected abstract IStorageMedium CreateMedium();

  /// <summary>
  /// Build a fresh medium that holds <paramref name="payload"/>. The default
  /// writes it through <see cref="IStorageMedium.WriteStream"/> on a
  /// <see cref="CreateMedium"/> medium; a read-only medium overrides it to
  /// seed its backend.
  /// </summary>
  protected virtual async Task<IStorageMedium> CreateMediumHolding(byte[] payload)
  {
    var medium = CreateMedium();
    using var input = new MemoryStream(payload);
    var written = await medium.WriteStream(input).Run();
    Assert.That(
      written,
      Is.InstanceOf<EffResult<FlowUnit>.Success>(),
      "WriteStream should succeed for a writable medium; a read-only medium overrides CreateMediumHolding."
    );
    return medium;
  }

  private static readonly byte[] Payload = [0x46, 0x6c, 0x6f, 0x77, 0x74, 0x68, 0x72, 0x75]; // "Flowthru"

  private static async Task<byte[]> ReadAll(IStorageMedium medium)
  {
    var readResult = await medium.ReadStream().Run();
    Assert.That(readResult, Is.InstanceOf<EffResult<Stream>.Success>());
    using var readStream = ((EffResult<Stream>.Success)readResult).Value;
    using var ms = new MemoryStream();
    await readStream.CopyToAsync(ms);
    return ms.ToArray();
  }

  // ── Existence laws ─────────────────────────────────────────────────────

  /// <summary>Fresh medium with no data yet returns <c>false</c> from <see cref="IStorageMedium.Exists"/>.</summary>
  [Test]
  public async Task ExistsBeforeAnyWriteLaw()
  {
    var medium = CreateMedium();
    var result = await medium.Exists().Run();
    Assert.That(result, Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(
      ((EffResult<bool>.Success)result).Value,
      Is.False,
      "A fresh medium with no prior write should report Exists() = false."
    );
  }

  /// <summary>A medium that holds data returns <c>true</c> from <see cref="IStorageMedium.Exists"/>.</summary>
  [Test]
  public async Task ExistsWhenHoldingDataLaw()
  {
    var medium = await CreateMediumHolding(Payload);

    var existsResult = await medium.Exists().Run();
    Assert.That(existsResult, Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(
      ((EffResult<bool>.Success)existsResult).Value,
      Is.True,
      "A medium holding data should report Exists() = true."
    );
  }

  // ── Read laws ──────────────────────────────────────────────────────────

  /// <summary><see cref="IStorageMedium.ReadStream"/> returns exactly the bytes the medium holds.</summary>
  [Test]
  public async Task ReadReturnsTheHeldBytesLaw()
  {
    var medium = await CreateMediumHolding(Payload);

    Assert.That(await ReadAll(medium), Is.EqualTo(Payload), "Bytes read should equal bytes held.");
  }

  // ── Write laws ─────────────────────────────────────────────────────────

  /// <summary>
  /// Bytes written via <see cref="IStorageMedium.WriteStream"/> are returned
  /// by <see cref="IStorageMedium.ReadStream"/>. Skipped for a read-only medium.
  /// </summary>
  [Test]
  public async Task WriteReadRoundTripLaw()
  {
    var medium = CreateMedium();
    if (!medium.Traits.CanWrite)
    {
      Assert.Pass("Medium is read-only (Traits.CanWrite=false); see WriteToReadOnlyFailsLaw.");
    }

    using var input = new MemoryStream(Payload);
    var writeResult = await medium.WriteStream(input).Run();
    Assert.That(writeResult, Is.InstanceOf<EffResult<FlowUnit>.Success>());

    Assert.That(
      await ReadAll(medium),
      Is.EqualTo(Payload),
      "Bytes read should equal bytes written."
    );
  }

  /// <summary>
  /// A read-only medium refuses <see cref="IStorageMedium.WriteStream"/> as a
  /// failed effect, never by throwing, and the refused write leaves nothing
  /// behind. Passes vacuously for a writable medium.
  /// </summary>
  [Test]
  public async Task WriteToReadOnlyFailsLaw()
  {
    var medium = CreateMedium();
    if (medium.Traits.CanWrite)
    {
      Assert.Pass("Medium is writable; WriteReadRoundTripLaw covers its writes.");
    }

    using var input = new MemoryStream(Payload);
    var writeResult = await medium.WriteStream(input).Run();
    Assert.That(
      writeResult,
      Is.InstanceOf<EffResult<FlowUnit>.Failure>(),
      "A read-only medium's write must fail as a value."
    );

    var exists = await medium.Exists().Run();
    Assert.That(((EffResult<bool>.Success)exists).Value, Is.False);
  }

  /// <summary>
  /// Overwriting held bytes with a shorter payload leaves exactly the shorter
  /// payload: nothing of the longer one survives past its end. Skipped for a
  /// read-only medium.
  /// </summary>
  [Test]
  public async Task OverwriteWithShorterPayloadTruncatesLaw()
  {
    var medium = await WritableHolding(LongPayload);
    if (medium is null)
      return;

    await Write(medium, new MemoryStream(Payload));

    Assert.That(
      await ReadAll(medium),
      Is.EqualTo(Payload),
      "A shorter write must replace the held bytes, not overwrite their start."
    );
  }

  /// <summary>
  /// An empty payload is a payload: once written, the medium exists and reads
  /// back no bytes. Skipped for a read-only medium.
  /// </summary>
  [Test]
  public async Task EmptyPayloadRoundTripsLaw()
  {
    var medium = await WritableHolding(Payload);
    if (medium is null)
      return;

    await Write(medium, new MemoryStream([]));

    var exists = await medium.Exists().Run();
    Assert.That(exists, Is.InstanceOf<EffResult<bool>.Success>());
    Assert.That(((EffResult<bool>.Success)exists).Value, Is.True, "An empty write exists.");
    Assert.That(await ReadAll(medium), Is.Empty, "An empty write reads back no bytes.");
  }

  /// <summary>
  /// <see cref="IStorageMedium.WriteStream"/> takes a forward-only input (a
  /// network body, a pipe): it reads the input to its end and never seeks or
  /// asks its length. Skipped for a read-only medium.
  /// </summary>
  [Test]
  public async Task WriteFromNonSeekableInputLaw()
  {
    var medium = CreateMedium();
    if (!medium.Traits.CanWrite)
    {
      Assert.Pass("Medium is read-only (Traits.CanWrite=false).");
    }

    using var inner = new MemoryStream(LongPayload);
    await Write(medium, new NonSeekableStream(inner));

    Assert.That(await ReadAll(medium), Is.EqualTo(LongPayload));
  }

  /// <summary>
  /// A writable medium keeps binary bytes (every byte value, NUL and bytes
  /// that aren't UTF-8 among them) exactly, or refuses them as a failed
  /// write, never by throwing, that leaves the bytes it held. It never reads
  /// back anything else. Skipped for a read-only medium.
  /// </summary>
  [Test]
  public async Task BinaryPayloadIsKeptOrRefusedLaw()
  {
    var medium = await WritableHolding(Payload);
    if (medium is null)
      return;

    EffResult<FlowUnit> written;
    using (var input = new NonSeekableStream(new MemoryStream(BinaryPayload)))
    {
      try
      {
        written = await medium.WriteStream(input).Run();
      }
      catch (Exception e)
      {
        Assert.Fail(
          $"WriteStream of binary bytes threw {e.GetType().Name} instead of keeping them or "
            + $"failing as a value: {e.Message}"
        );
        return;
      }
    }

    if (written is EffResult<FlowUnit>.Success)
      Assert.That(
        await ReadAll(medium),
        Is.EqualTo(BinaryPayload),
        "Kept bytes read back exactly."
      );
    else
      Assert.That(
        await ReadAll(medium),
        Is.EqualTo(Payload),
        "A refused write leaves what was held."
      );
  }

  /// <summary>
  /// Reading a medium that holds nothing fails as a value, never by throwing:
  /// pre-flight and the runner read a missing source as an error they report.
  /// </summary>
  [Test]
  public async Task ReadOfMissingFailsAsAValueLaw()
  {
    var medium = CreateMedium();

    EffResult<Stream> result;
    try
    {
      result = await medium.ReadStream().Run();
    }
    catch (Exception e)
    {
      Assert.Fail(
        $"ReadStream of a missing source threw {e.GetType().Name} instead of failing as a value: {e.Message}"
      );
      return;
    }

    if (result is EffResult<Stream>.Success { Value: var stream })
    {
      await stream.DisposeAsync();
      Assert.Fail("ReadStream of a medium that holds nothing must fail, not succeed.");
    }
  }

  /// <summary>
  /// 4 KiB of printable ASCII: longer than <see cref="Payload"/>, and text,
  /// which every writable medium keeps.
  /// </summary>
  private static readonly byte[] LongPayload = Enumerable
    .Range(0, 4096)
    .Select(i => (byte)('a' + i % 26))
    .ToArray();

  /// <summary>
  /// Every byte value, 0 to 255, sixteen times over (4 KiB): NUL, and
  /// sequences that aren't UTF-8.
  /// </summary>
  private static readonly byte[] BinaryPayload = Enumerable
    .Range(0, 4096)
    .Select(i => (byte)(i % 256))
    .ToArray();

  /// <summary>
  /// A medium holding <paramref name="payload"/>, or <c>null</c> (and the law
  /// passes) when the medium is read-only.
  /// </summary>
  private async Task<IStorageMedium?> WritableHolding(byte[] payload)
  {
    if (!CreateMedium().Traits.CanWrite)
    {
      Assert.Pass("Medium is read-only (Traits.CanWrite=false).");
      return null;
    }
    return await CreateMediumHolding(payload);
  }

  private static async Task Write(IStorageMedium medium, Stream input)
  {
    await using (input)
    {
      var written = await medium.WriteStream(input).Run();
      Assert.That(written, Is.InstanceOf<EffResult<FlowUnit>.Success>(), $"{written}");
    }
  }

  // ── Inspect-target law ─────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IStorageMedium.ProbeWriteTarget"/> answers as a value. For a
  /// writable medium the answer is valid when the target is reachable;
  /// a read-only medium only has to answer (pre-flight reports writes to a
  /// read-only item through its binding, not this probe).
  /// </summary>
  [Test]
  public async Task ProbeWriteTargetReturnsValidForWritableMediumLaw()
  {
    var medium = CreateMedium();
    var result = await medium.ProbeWriteTarget().Run();
    Assert.That(result, Is.InstanceOf<EffResult<ValidationResult>.Success>());
    if (!medium.Traits.CanWrite)
    {
      Assert.Pass("Medium is read-only; the probe answered as a value.");
    }

    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(
      validation.IsValid,
      Is.True,
      $"ProbeWriteTarget should succeed for a writable medium. "
        + $"Errors: {string.Join("; ", validation.Errors.Select(e => e.Message))}"
    );
  }

  // ── Description laws ───────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IStorageMedium.Traits"/> and
  /// <see cref="IStorageMedium.ServiceDependencies"/> describe the medium:
  /// non-null, the same on every read, and unchanged by holding data.
  /// Scheduling and pre-flight read them without I/O.
  /// </summary>
  [Test]
  public async Task DescriptionIsStableLaw()
  {
    var medium = await CreateMediumHolding(Payload);

    Assert.That(medium.Traits, Is.Not.Null);
    Assert.That(medium.Traits, Is.EqualTo(medium.Traits));
    Assert.That(medium.Traits, Is.EqualTo(CreateMedium().Traits));
    Assert.That(medium.ServiceDependencies, Is.Not.Null);
    Assert.That(medium.ServiceDependencies, Is.EqualTo(medium.ServiceDependencies));
    Assert.That(medium.ServiceDependencies, Has.None.Null);
  }
}
