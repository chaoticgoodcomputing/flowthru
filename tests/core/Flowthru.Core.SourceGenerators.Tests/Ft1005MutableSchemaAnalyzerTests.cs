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

  /// <summary>
  /// ADR 0012 also rules out mutable collections, but they aren't reported
  /// yet: the Python Arrow marshaller supports <c>List&lt;T&gt;</c> and
  /// <c>T[]</c>, not the read-only collection types.
  /// </summary>
  [TestCase("public List<int> Values { get; init; } = new();")]
  [TestCase("public double[] Coefficients { get; init; } = [];")]
  public async Task AMutableCollection_IsNotYetReported(string member)
  {
    Assert.That(await Ft1005(member), Is.Empty);
  }
}
