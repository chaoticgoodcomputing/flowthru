using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Storage;

/// <summary>Runs <see cref="ISupportsDeleteLaws"/> against <see cref="FileStorageMedium"/>.</summary>
[LawsSubject(typeof(FileStorageMedium))]
[TestFixture]
public class FileStorageMediumDeleteLaws : ISupportsDeleteLaws
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  protected override ISupportsDelete CreateEmpty() => new FileStorageMedium(_dir.Fresh(".bin"));

  protected override Task<ISupportsDelete> CreateHoldingData()
  {
    var path = _dir.Fresh(".bin");
    File.WriteAllBytes(path, [1, 2, 3]);
    return Task.FromResult<ISupportsDelete>(new FileStorageMedium(path));
  }

  protected override FlowIO<bool> Exists(ISupportsDelete subject) =>
    ((FileStorageMedium)subject).Exists();
}

/// <summary>Runs <see cref="ISupportsDeleteLaws"/> against <see cref="MemoryStorageAdapter{T}"/>.</summary>
[LawsSubject(typeof(MemoryStorageAdapter<>))]
[TestFixture]
public class MemoryStorageAdapterDeleteLaws : ISupportsDeleteLaws
{
  protected override ISupportsDelete CreateEmpty() => new MemoryStorageAdapter<int>();

  protected override async Task<ISupportsDelete> CreateHoldingData()
  {
    var adapter = new MemoryStorageAdapter<int>();
    await adapter.Save(42).Run();
    return adapter;
  }

  protected override FlowIO<bool> Exists(ISupportsDelete subject) =>
    ((MemoryStorageAdapter<int>)subject).Exists();
}

/// <summary>
/// Runs <see cref="ISupportsDeleteLaws"/> against
/// <see cref="ComposedStorageAdapter{TContainer, TRow}"/>: it deletes through
/// a file medium, and refuses over a medium that can't delete.
/// </summary>
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
[TestFixture]
public class ComposedStorageAdapterDeleteLaws : ISupportsDeleteLaws
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  private static ComposedStorageAdapter<IEnumerable<TestRow>, TestRow> Over(
    IStorageMedium medium
  ) => new(medium, new JsonFormatSerializer<TestRow>(), new EnumerableContainerAdapter<TestRow>());

  protected override ISupportsDelete CreateEmpty() =>
    Over(new FileStorageMedium(_dir.Fresh(".json")));

  protected override async Task<ISupportsDelete> CreateHoldingData()
  {
    var adapter = Over(new FileStorageMedium(_dir.Fresh(".json")));
    await adapter.Save([new TestRow { Id = 1, Name = "alpha" }]).Run();
    return adapter;
  }

  protected override Task<ISupportsDelete?> CreateUndeletable() =>
    Task.FromResult<ISupportsDelete?>(Over(new HeldBytesMedium("[]"u8.ToArray())));

  protected override FlowIO<bool> Exists(ISupportsDelete subject) =>
    ((IStorageAdapter<IEnumerable<TestRow>>)subject).Exists();
}

/// <summary>
/// Runs <see cref="ISupportsDeleteLaws"/> against
/// <see cref="SingletonJsonAdapter{T}"/>: it deletes through a file medium,
/// and refuses over a medium that can't delete.
/// </summary>
[LawsSubject(typeof(SingletonJsonAdapter<>))]
[TestFixture]
public class SingletonJsonAdapterDeleteLaws : ISupportsDeleteLaws
{
  private readonly TempDirectory _dir = new();

  [SetUp]
  public void SetUp() => _dir.Create();

  [TearDown]
  public void TearDown() => _dir.Delete();

  protected override ISupportsDelete CreateEmpty() =>
    new SingletonJsonAdapter<SingletonRow>(_dir.Fresh(".json"));

  protected override async Task<ISupportsDelete> CreateHoldingData()
  {
    var adapter = new SingletonJsonAdapter<SingletonRow>(_dir.Fresh(".json"));
    await adapter
      .Save(
        new SingletonRow
        {
          Id = Guid.NewGuid(),
          Name = "alpha",
          Value = 1,
        }
      )
      .Run();
    return adapter;
  }

  protected override Task<ISupportsDelete?> CreateUndeletable() =>
    Task.FromResult<ISupportsDelete?>(
      new SingletonJsonAdapter<SingletonRow>(new HeldBytesMedium("{}"u8.ToArray()))
    );

  protected override FlowIO<bool> Exists(ISupportsDelete subject) =>
    ((IStorageAdapter<SingletonRow>)subject).Exists();
}

/// <summary>A medium holding fixed bytes that it can neither overwrite nor delete.</summary>
internal sealed class HeldBytesMedium(byte[] bytes) : IStorageMedium
{
  public StorageTraits Traits { get; } = new() { CanWrite = false };

  public FlowIO<Stream> ReadStream() =>
    FlowIO.Pure<Stream>(new MemoryStream(bytes, writable: false));

  public FlowIO<FlowUnit> WriteStream(Stream stream) =>
    FlowIO.Fail<FlowUnit>(
      new RuntimeError.External(
        "HeldBytesMedium.WriteStream",
        new InvalidOperationException("read-only")
      )
    );

  public FlowIO<bool> Exists() => FlowIO.Pure(true);

  public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];
}
