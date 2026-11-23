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
}
