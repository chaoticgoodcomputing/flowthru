using System.Collections.Immutable;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Storage;

/// <summary>A row with each read-only collection shape FT1005 accepts.</summary>
[FlowthruSchema]
public sealed partial record ReadOnlyCollectionRow
{
  public required string Name { get; init; }
  public IReadOnlyList<int> List { get; init; } = [];
  public ImmutableArray<int> Array { get; init; }
  public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();
}

/// <summary>
/// The JSON row serializer and singleton adapter round-trip every read-only
/// collection shape, and write a <c>default</c> <see cref="ImmutableArray{T}"/>
/// as null (the Python Arrow marshaller's null cell) instead of throwing.
/// </summary>
[TestFixture]
public class ReadOnlyCollectionJsonTests
{
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-rocoll-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_dir))
      Directory.Delete(_dir, recursive: true);
  }

  private static readonly ReadOnlyCollectionRow Populated =
    new()
    {
      Name = "a",
      List = [1, 2],
      Array = [3, 4],
      Counts = new Dictionary<string, int> { ["x"] = 5 },
    };

  private static async Task<(List<ReadOnlyCollectionRow> Rows, string Json)> RowRoundTrip(
    params ReadOnlyCollectionRow[] rows
  )
  {
    var serializer = new JsonFormatSerializer<ReadOnlyCollectionRow>();
    using var stream = new MemoryStream();
    await serializer.SerializeRows(stream, rows.ToAsyncEnumerable());
    var json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
    stream.Position = 0;
    var back = new List<ReadOnlyCollectionRow>();
    await foreach (var row in serializer.DeserializeRows(stream))
      back.Add(row);
    return (back, json);
  }

  [Test]
  public async Task RowSerializer_RoundTripsEveryShape()
  {
    var (rows, _) = await RowRoundTrip(Populated);

    var row = rows.Single();
    Assert.That(row.List, Is.EqualTo(new[] { 1, 2 }));
    Assert.That(row.Array, Is.EqualTo(new[] { 3, 4 }));
    Assert.That(row.Counts, Is.EquivalentTo(new Dictionary<string, int> { ["x"] = 5 }));
  }

  [Test]
  public async Task RowSerializer_WritesADefaultImmutableArrayAsNull()
  {
    var (rows, json) = await RowRoundTrip(new ReadOnlyCollectionRow { Name = "a" });

    Assert.That(json, Does.Contain("\"Array\": null"));
    Assert.That(rows.Single().Array.IsDefault, Is.True);
  }

  [Test]
  public async Task RowSerializer_KeepsAnEmptyImmutableArrayEmpty()
  {
    var (rows, _) = await RowRoundTrip(new ReadOnlyCollectionRow { Name = "a", Array = [] });

    Assert.That(rows.Single().Array.IsDefault, Is.False);
    Assert.That(rows.Single().Array, Is.Empty);
  }

  [Test]
  public async Task SingletonAdapter_RoundTripsADefaultImmutableArray()
  {
    var adapter = new SingletonJsonAdapter<ReadOnlyCollectionRow>(Path.Combine(_dir, "row.json"));

    var save = await adapter.Save(new ReadOnlyCollectionRow { Name = "a" }).Run();
    Assert.That(save, Is.InstanceOf<EffResult<FlowUnit>.Success>(), save.ToString());
    var load = await adapter.Load().Run();

    Assert.That(((EffResult<ReadOnlyCollectionRow>.Success)load).Value.Array.IsDefault, Is.True);
  }

  [Test]
  public async Task SingletonAdapter_RoundTripsEveryShape()
  {
    var adapter = new SingletonJsonAdapter<ReadOnlyCollectionRow>(Path.Combine(_dir, "row.json"));

    await adapter.Save(Populated).Run();
    var row = ((EffResult<ReadOnlyCollectionRow>.Success)await adapter.Load().Run()).Value;

    Assert.That(row.List, Is.EqualTo(new[] { 1, 2 }));
    Assert.That(row.Array, Is.EqualTo(new[] { 3, 4 }));
    Assert.That(row.Counts, Is.EquivalentTo(new Dictionary<string, int> { ["x"] = 5 }));
  }
}
