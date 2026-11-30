using Flowthru.Core.SourceGenerators.Schema;
using Flowthru.Data.Schema;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="MutableSchemaAnalyzer"/>, the <c>FT1005</c> analyzer.
/// ADR 0012: checks and steps share loaded data, so an item schema must be
/// immutable; a <c>set</c> accessor is a build error.
/// </summary>
[TestFixture]
public class Ft1005MutableSchemaAnalyzerTests
{
  private static async Task<List<Microsoft.CodeAnalysis.Diagnostic>> Ft1005(string members)
  {
    var source = $$"""
      using System.Collections.Generic;
      using System.Collections.Immutable;
      using System.Collections.ObjectModel;
      using Flowthru.Data.Schema;

      namespace Sample;

      [FlowthruSchema]
      public partial record Row
      {
        {{members}}
      }

      public partial record NotASchema
      {
        public int Count { get; set; }
        public List<int> Values { get; init; } = new();
      }
      """;
    var diags = await AnalyzerTestHarness.RunAsync(
      new MutableSchemaAnalyzer(),
      source,
      typeof(FlowthruSchemaAttribute).Assembly
    );
    return diags.Where("FT1005").ToList();
  }

  [Test]
  public async Task ASetAccessor_FiresFt1005()
  {
    var diags = await Ft1005("public int Count { get; set; }");

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("Count").And.Contain("init"));
  }

  [Test]
  public async Task APrivateSetAccessor_FiresFt1005()
  {
    Assert.That(await Ft1005("public int Count { get; private set; }"), Has.Count.EqualTo(1));
  }

  [TestCase("public int Count { get; init; }")]
  [TestCase("public required string Name { get; init; }")]
  [TestCase("public int Computed => 1;")]
  [TestCase("public IReadOnlyList<int> Values { get; init; } = [];")]
  [TestCase(
    "public IReadOnlyDictionary<string, int> Values { get; init; } = new Dictionary<string, int>();"
  )]
  [TestCase("public ImmutableArray<int> Values { get; init; }")]
  [TestCase("public IEnumerable<int> Values { get; init; } = [];")]
  [TestCase("private int Hidden { get; set; }")]
  public async Task AnImmutableMember_IsQuiet(string member)
  {
    Assert.That(await Ft1005(member), Is.Empty);
  }

  [TestCase("public List<int> Values { get; init; } = new();", "List<int>")]
  [TestCase("public IList<int> Values { get; init; } = new List<int>();", "IList<int>")]
  [TestCase("public ICollection<int> Values { get; init; } = new List<int>();", "ICollection<int>")]
  [TestCase("public Collection<int> Values { get; init; } = new();", "Collection<int>")]
  [TestCase("public double[] Coefficients { get; init; } = [];", "double[]")]
  [TestCase("public string[,] Grid { get; init; } = new string[0, 0];", "string[,]")]
  [TestCase(
    "public Dictionary<string, int> Counts { get; init; } = new();",
    "Dictionary<string, int>"
  )]
  [TestCase(
    "public IDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();",
    "IDictionary<string, int>"
  )]
  [TestCase("public HashSet<int> Ids { get; init; } = new();", "HashSet<int>")]
  [TestCase("public List<int>? Values { get; init; }", "List<int>")]
  public async Task AMutableCollection_FiresFt1005OnTheType(string member, string flagged)
  {
    var diags = await Ft1005(member);

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(
      diags[0]
        .Location.SourceTree!.ToString()
        .Substring(diags[0].Location.SourceSpan.Start, diags[0].Location.SourceSpan.Length),
      Is.EqualTo(flagged)
    );
    Assert.That(diags[0].GetMessage(), Does.Contain(flagged).And.Contain("mutable collection"));
  }

  [Test]
  public async Task AMutableCollection_NestedInAReadOnlyOne_FiresOnTheInnerType()
  {
    var diags = await Ft1005("public IReadOnlyList<List<int>> Rows { get; init; } = [];");

    Assert.That(diags, Has.Count.EqualTo(1));
    var span = diags[0].Location.SourceSpan;
    Assert.That(
      diags[0].Location.SourceTree!.ToString().Substring(span.Start, span.Length),
      Is.EqualTo("List<int>")
    );
  }

  [Test]
  public async Task AMutableCollection_InAPositionalRecordParameter_Fires()
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new MutableSchemaAnalyzer(),
      """
      using System.Collections.Generic;
      using Flowthru.Data.Schema;

      namespace Sample;

      [FlowthruSchema]
      public partial record Row(List<int> Values);
      """,
      typeof(FlowthruSchemaAttribute).Assembly
    );

    Assert.That(diags.Where("FT1005").ToList(), Has.Count.EqualTo(1));
  }

  /// <summary>
  /// <c>byte[]</c> is a binary scalar column (FlowthruColumn, Arrow
  /// <c>Binary</c>, EF Core <c>bytea</c>), not a collection of items.
  /// </summary>
  [Test]
  public async Task AByteArray_IsQuiet()
  {
    Assert.That(await Ft1005("public byte[] Payload { get; init; } = [];"), Is.Empty);
  }

  [Test]
  public async Task AMutableCollectionWithASetter_FiresTwice()
  {
    Assert.That(
      await Ft1005("public List<int> Values { get; set; } = new();"),
      Has.Count.EqualTo(2)
    );
  }
}
