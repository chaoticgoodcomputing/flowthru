using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for <see cref="Ft1427RemoveCheckExistsFix"/>: a <c>.CheckExists()</c>
/// that restates the default is removed from its chain, with its line when it
/// has one, keeping a comment above it.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1427Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Quality
    {
        [System.Flags]
        public enum CheckAt
        {
            PreFlightSample = 1, PreFlightFull = 2, BeforeWrite = 4,
            AfterWrite = 8, BeforeRead = 16, OnDemand = 32, Auto = 64,
        }
    }

    namespace Flowthru.Data.Catalog
    {
        using System;
        using Flowthru.Data.Quality;

        public sealed class SingleEnvironment { }

        public sealed class BindingBuilder { public object Json() => new(); }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> ReadOnly() => this;
            public ItemAnchor<T, TEnv> CheckExists(CheckAt at = CheckAt.Auto) => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder, object> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }
    }
    """;

  private static string Catalog(string member, int index = 0) =>
    $$"""
      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Catalog;
          using Flowthru.Data.Quality;

          public class Catalog{{index}}
          {
              {{member}}
          }
      }
      """;

  private static CSharpCodeFixTest<
    DefaultBuiltinCheckAnalyzer,
    Ft1427RemoveCheckExistsFix,
    NUnit4Verifier
  > Test(params (string Before, string After)[] documents)
  {
    var test =
      new CSharpCodeFixTest<
        DefaultBuiltinCheckAnalyzer,
        Ft1427RemoveCheckExistsFix,
        NUnit4Verifier
      >();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    for (var i = 0; i < documents.Length; i++)
    {
      test.TestState.Sources.Add(($"/0/Catalog{i}.cs", Catalog(documents[i].Before, i)));
      test.FixedState.Sources.Add(($"/0/Catalog{i}.cs", Catalog(documents[i].After, i)));
    }
    return test;
  }

  [Test]
  public async Task ACallOnItsOwnLine_IsRemovedWithItsLine_KeepingTheCommentAbove() =>
    await Test(
        (
          """
          public object Rows => Item.Of<IEnumerable<int>>("Rows")
                      .ReadOnly()
                      // Fail fast when the file is missing.
                      .{|FT1427:CheckExists()|}
                      .Bind(b => b.Json());
          """,
          """
          public object Rows => Item.Of<IEnumerable<int>>("Rows")
                      .ReadOnly()
                      // Fail fast when the file is missing.
                      .Bind(b => b.Json());
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task ACallEndingTheChain_JoinsTheSemicolonOntoTheLineBefore() =>
    await Test(
        (
          """
          public object Rows => Item.Of<IEnumerable<int>>("Rows")
                      .ReadOnly()
                      .{|FT1427:CheckExists(at: CheckAt.Auto)|};
          """,
          """
          public object Rows => Item.Of<IEnumerable<int>>("Rows")
                      .ReadOnly();
          """
        )
      )
      .RunAsync();

  [Test]
  public async Task ACallInsideALine_IsRemovedAlone() =>
    await Test(
        (
          """public object Rows => Item.Of<IEnumerable<int>>("Rows").{|FT1427:CheckExists()|}.Bind(b => b.Json());""",
          """public object Rows => Item.Of<IEnumerable<int>>("Rows").Bind(b => b.Json());"""
        )
      )
      .RunAsync();

  [Test]
  public async Task FixAll_RemovesEveryCall_AcrossDocuments_InOnePass()
  {
    var test = Test(
      (
        """public object Rows => Item.Of<IEnumerable<int>>("Rows").{|FT1427:CheckExists()|}.Bind(b => b.Json());""",
        """public object Rows => Item.Of<IEnumerable<int>>("Rows").Bind(b => b.Json());"""
      ),
      (
        """public object Totals => Item.Of<int>("Totals").ReadOnly().{|FT1427:CheckExists()|};""",
        """public object Totals => Item.Of<int>("Totals").ReadOnly();"""
      )
    );
    // One pass fixes the project or solution; a document-scoped pass fixes one.
    test.NumberOfFixAllIterations = 1;
    test.NumberOfFixAllInDocumentIterations = 2;
    await test.RunAsync();
  }
}
