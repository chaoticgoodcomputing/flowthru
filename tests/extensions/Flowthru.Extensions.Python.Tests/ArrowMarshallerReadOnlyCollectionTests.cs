using System.Collections.Immutable;
using Apache.Arrow.Types;
using Flowthru.Data.Schema;
using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// Pins the marshaller's handling of the read-only collection shapes that
/// ADR 0012 asks item schemas to use (FT1005): <c>IReadOnlyList&lt;T&gt;</c>
/// and <c>ImmutableArray&lt;T&gt;</c>. Both map to Arrow's
/// <see cref="ListType"/> and read back as the declared container.
/// </summary>
[TestFixture]
[Category("Python")]
public class ArrowMarshallerReadOnlyCollectionTests
{
  [FlowthruSchema]
  public partial record ReadOnlyListRow
  {
    public required int Id { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }
    public required IReadOnlyList<IReadOnlyList<int>> Matrix { get; init; }
  }

  [FlowthruSchema]
  public partial record ImmutableArrayRow
  {
    public required int Id { get; init; }
    public required ImmutableArray<double> Scores { get; init; }
    public required ImmutableArray<ImmutableArray<string>> Groups { get; init; }
    public ImmutableArray<int>? Optional { get; init; }
  }

  [Test]
  public void Schema_Maps_ReadOnlyList_And_ImmutableArray_To_ListType()
  {
    var readOnly = ArrowSchemaMapper.BuildArrowSchema<ReadOnlyListRow>();
    var tags = (ListType)readOnly.FieldsList.Single(f => f.Name == "Tags").DataType;
    Assert.That(tags.ValueDataType, Is.InstanceOf<StringType>());

    var immutable = ArrowSchemaMapper.BuildArrowSchema<ImmutableArrayRow>();
    var scoresField = immutable.FieldsList.Single(f => f.Name == "Scores");
    Assert.That(((ListType)scoresField.DataType).ValueDataType, Is.InstanceOf<DoubleType>());
    Assert.That(scoresField.IsNullable, Is.True, "a default ImmutableArray is written as null");
    var groups = (ListType)immutable.FieldsList.Single(f => f.Name == "Groups").DataType;
    Assert.That(groups.ValueDataType, Is.InstanceOf<ListType>());
  }

  [Test]
  public void Roundtrip_ReadOnlyList_Properties_Preserve_Values()
  {
    var rows = new[]
    {
      new ReadOnlyListRow
      {
        Id = 1,
        Tags = ["a", "b"],
        Matrix =
        [
          [1, 2],
          [3],
        ],
      },
      new ReadOnlyListRow
      {
        Id = 2,
        Tags = [],
        Matrix = [],
      },
    };

    var recovered = ArrowMarshaller
      .FromRecordBatch<ReadOnlyListRow>(ArrowMarshaller.ToRecordBatch(rows))
      .ToList();

    Assert.That(recovered[0].Tags, Is.EqualTo(new[] { "a", "b" }));
    Assert.That(recovered[0].Matrix, Has.Count.EqualTo(2));
    Assert.That(recovered[0].Matrix[0], Is.EqualTo(new[] { 1, 2 }));
    Assert.That(recovered[0].Matrix[1], Is.EqualTo(new[] { 3 }));
    Assert.That(recovered[1].Tags, Is.Empty);
    Assert.That(recovered[1].Matrix, Is.Empty);
  }

  [Test]
  public void Roundtrip_ImmutableArray_Properties_Preserve_Values()
  {
    var rows = new[]
    {
      new ImmutableArrayRow
      {
        Id = 1,
        Scores = [0.1, 0.2],
        Groups =
        [
          ["x"],
          ["y", "z"],
        ],
        Optional = [7],
      },
      new ImmutableArrayRow
      {
        Id = 2,
        Scores = [],
        Groups = [],
        Optional = null,
      },
    };

    var recovered = ArrowMarshaller
      .FromRecordBatch<ImmutableArrayRow>(ArrowMarshaller.ToRecordBatch(rows))
      .ToList();

    Assert.That(recovered[0].Scores, Is.EqualTo(new[] { 0.1, 0.2 }));
    Assert.That(recovered[0].Groups, Has.Length.EqualTo(2));
    Assert.That(recovered[0].Groups[1], Is.EqualTo(new[] { "y", "z" }));
    Assert.That(recovered[0].Optional, Is.EqualTo(new[] { 7 }));
    Assert.That(recovered[1].Scores.IsDefault, Is.False);
    Assert.That(recovered[1].Scores, Is.Empty);
    Assert.That(recovered[1].Optional, Is.Null);
  }

  /// <summary>
  /// A <c>default</c> <c>ImmutableArray&lt;T&gt;</c> has no backing array, so
  /// enumerating it throws. The marshaller writes it as a null list cell and
  /// reads a null cell back as <c>default</c>.
  /// </summary>
  [Test]
  public void Roundtrip_Default_ImmutableArray_Becomes_Null_Cell_And_Back()
  {
    var rows = new[]
    {
      new ImmutableArrayRow
      {
        Id = 1,
        Scores = default,
        Groups = [],
      },
    };

    var batch = ArrowMarshaller.ToRecordBatch(rows);
    Assert.That(batch.Column(1).IsNull(0), Is.True);

    var recovered = ArrowMarshaller.FromRecordBatch<ImmutableArrayRow>(batch).Single();
    Assert.That(recovered.Scores.IsDefault, Is.True);
  }
}
