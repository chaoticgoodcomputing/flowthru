using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Schema.Column;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for FT1006: two <c>[FlowthruColumn]</c> declarations of one NewType
/// give it different definitions; the fix removes one.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1006Tests
{
  private const string Stubs = """
    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Flowthru.Data.Schema
    {
        [System.AttributeUsage(System.AttributeTargets.Property)]
        public sealed class FlowthruColumnAttribute : System.Attribute
        {
            public FlowthruColumnAttribute(System.Type backingType) { }
            public string? Definition { get; set; }
        }
    }

    namespace TestProject
    {
        public readonly record struct CompanyId(string Value);
    }
    """;

  private static string Schemas(string company, string review) =>
    Stubs
    + $$"""

      #nullable enable
      namespace TestProject
      {
          using Flowthru.Data.Schema;

          public class Company
          {
              {{company}}
              public CompanyId Id { get; init; }
          }

          public class Review
          {
              {{review}}
              public CompanyId? CompanyId { get; init; }
          }
      }
      """;

  [Test]
  public async Task ConflictingDefinitions_AreReported_AndTheFixRemovesOne()
  {
    var source = Schemas(
      """[FlowthruColumn(typeof(string), {|#0:Definition = "https://a.example/CompanyId"|})]""",
      """[FlowthruColumn(typeof(string), {|#1:Definition = "https://b.example/CompanyId"|})]"""
    );
    var fixedSource = Schemas(
      """[FlowthruColumn(typeof(string))]""",
      """[FlowthruColumn(typeof(string), Definition = "https://b.example/CompanyId")]"""
    );
    var expected = new[] { 0, 1 }
      .Select(i =>
        new DiagnosticResult(ColumnGeneratorDiagnostics.ConflictingDefinition)
          .WithLocation(i)
          .WithArguments(
            "CompanyId",
            "\"https://a.example/CompanyId\", \"https://b.example/CompanyId\""
          )
      )
      .ToArray();

    var test = new CSharpCodeFixTest<
      ColumnDefinitionConflictAnalyzer,
      Ft1006RemoveConflictingDefinitionFix,
      NUnit4Verifier
    >
    {
      TestCode = source,
      FixedCode = fixedSource,
      CodeActionIndex = 0,
      // The fix is offered at each site; FixOne applies it at the first.
      // A compilation-end diagnostic is non-local; the IDE still offers its fix.
      CodeFixTestBehaviors =
        CodeFixTestBehaviors.FixOne
        | CodeFixTestBehaviors.SkipFixAllCheck
        | CodeFixTestBehaviors.SkipLocalDiagnosticCheck,
    };
    test.ExpectedDiagnostics.AddRange(expected);
    test.FixedState.ExpectedDiagnostics.Clear();
    await test.RunAsync();
  }

  [Test]
  public async Task OneDefinition_RepeatedOrWrittenOnce_IsFine()
  {
    var source = Schemas(
      """[FlowthruColumn(typeof(string), Definition = "https://a.example/CompanyId")]""",
      """[FlowthruColumn(typeof(string))]"""
    );

    await new CSharpAnalyzerTest<ColumnDefinitionConflictAnalyzer, NUnit4Verifier>
    {
      TestCode = source,
    }.RunAsync();
  }
}
