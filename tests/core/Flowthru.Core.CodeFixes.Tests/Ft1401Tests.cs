using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1401 code fix: a row item's single-value
/// <c>.Check(condition: rows =&gt; rows.All(predicate))</c> is exactly
/// <c>.CheckEach(condition: predicate)</c>, so the fix rewrites it.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1401Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;
        using System.Collections.Generic;

        public sealed class SingleEnvironment { }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public static class ItemAnchorCheckExtensions
        {
            public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
                this ItemAnchor<IEnumerable<TRow>, TEnv> item, Func<TRow, bool> condition, string label) => item;
        }
    }
    """;

  private static string Consumer(string declaration) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using System.Collections.Generic;
          using System.Linq;
          using Flowthru.Data.Catalog;

          public sealed class Company { public string Id { get; } = ""; }

          public class Catalog
          {
              public object Companies =>
                  {{declaration}};
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<RowItemValueCheckAnalyzer, Ft1401UseCheckEachFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task AllOverRows_BecomesCheckEach()
  {
    await Verify(
      Consumer(
        """Item.Of<IEnumerable<Company>>("Companies").{|FT1401:Check|}(condition: rows => rows.All(c => c.Id.Length > 0), label: "ids should not be blank")"""
      ),
      Consumer(
        """Item.Of<IEnumerable<Company>>("Companies").CheckEach(condition: c => c.Id.Length > 0, label: "ids should not be blank")"""
      )
    );
  }

  [Test]
  public async Task OtherLinq_HasNoFix()
  {
    var source = Consumer(
      """Item.Of<IEnumerable<Company>>("Companies").{|FT1401:Check|}(condition: rows => rows.Count() > 0, label: "should not be empty")"""
    );
    await Verify(source, source);
  }
}
