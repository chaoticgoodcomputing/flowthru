using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Schema;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1005 code fix: a schema's <c>set</c> becomes <c>init</c>.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1005Tests
{
  private const string Stubs = """
    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Flowthru.Data.Schema
    {
        [System.AttributeUsage(System.AttributeTargets.Class)]
        public sealed class FlowthruSchemaAttribute : System.Attribute { }
    }
    """;

  private static string Schema(string member) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Schema;

          [FlowthruSchema]
          public partial class Row
          {
              {{member}}
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<MutableSchemaAnalyzer, Ft1005UseInitFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task ASetAccessor_BecomesInit()
  {
    await Verify(
      Schema("public int Count { get; {|FT1005:set|}; }"),
      Schema("public int Count { get; init; }")
    );
  }

  [Test]
  public async Task APrivateSetAccessor_BecomesPrivateInit()
  {
    await Verify(
      Schema("public int Count { get; private {|FT1005:set|}; }"),
      Schema("public int Count { get; private init; }")
    );
  }

  private static Task VerifyCollection(
    string source,
    string fixedSource,
    string? equivalenceKey = null
  ) =>
    new CSharpCodeFixTest<MutableSchemaAnalyzer, Ft1005UseReadOnlyCollectionFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
      CodeActionEquivalenceKey = equivalenceKey,
    }.RunAsync();

  [Test]
  public async Task AList_BecomesIReadOnlyList_AndItsTargetTypedNewIsSpelledOut()
  {
    // Not `[]`: a collection expression typed as IReadOnlyList<T> is fixed
    // size, which EF Core owned collections reject when they load.
    await VerifyCollection(
      Schema("public {|FT1005:List<int>|} Values { get; init; } = new();"),
      Schema("public IReadOnlyList<int> Values { get; init; } = new List<int>();")
    );
  }

  [Test]
  public async Task AnExplicitListInitializer_IsKept()
  {
    await VerifyCollection(
      Schema("public {|FT1005:List<int>|} Values { get; init; } = new List<int> { 1 };"),
      Schema("public IReadOnlyList<int> Values { get; init; } = new List<int> { 1 };")
    );
  }

  [Test]
  public async Task ADictionary_BecomesIReadOnlyDictionary_AndItsTargetTypedNewIsSpelledOut()
  {
    await VerifyCollection(
      Schema("public {|FT1005:Dictionary<string, int>|} Counts { get; init; } = new();"),
      Schema(
        "public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();"
      )
    );
  }

  [Test]
  public async Task AnArray_BecomesIReadOnlyList()
  {
    await VerifyCollection(
      Schema("public {|FT1005:double[]|} Coefficients { get; init; } = new double[0];"),
      Schema("public IReadOnlyList<double> Coefficients { get; init; } = new double[0];"),
      "Ft1005UseReadOnlyCollectionFix:IReadOnlyList"
    );
  }

  [Test]
  public async Task AnArray_WithoutAKey_BecomesIReadOnlyList()
  {
    await VerifyCollection(
      Schema("public {|FT1005:double[]|} Coefficients { get; init; }"),
      Schema("public IReadOnlyList<double> Coefficients { get; init; }")
    );
  }

  /// <summary>
  /// EF Core can't store an ImmutableArray, so the fix doesn't steer to it;
  /// IReadOnlyList holds in every serializer that holds a collection.
  /// </summary>
  [Test]
  public void AnArray_IsNotOfferedImmutableArray()
  {
    Assert.That(
      async () =>
        await VerifyCollection(
          Schema("public {|FT1005:double[]|} Coefficients { get; init; }"),
          Schema("public ImmutableArray<double> Coefficients { get; init; }")
            .Replace(
              "using System.Collections.Generic;\n",
              "using System.Collections.Generic;\n    using System.Collections.Immutable;\n"
            ),
          "Ft1005UseReadOnlyCollectionFix:ImmutableArray"
        ),
      Throws.Exception
    );
  }

  [Test]
  public async Task ANestedList_BecomesIReadOnlyList()
  {
    await VerifyCollection(
      Schema(
        "public IReadOnlyList<{|FT1005:List<int>|}> Rows { get; init; } = new List<List<int>>();"
      ),
      Schema(
        "public IReadOnlyList<IReadOnlyList<int>> Rows { get; init; } = new List<List<int>>();"
      )
    );
  }

  [Test]
  public async Task ASet_HasNoFix()
  {
    var source = Schema("public {|FT1005:HashSet<int>|} Ids { get; init; } = new();");
    await VerifyCollection(source, source);
  }
}
