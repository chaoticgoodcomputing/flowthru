using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1414 code fix: <c>.AsStream()</c> on an item declared
/// without <c>.Streamable()</c> adds the opt-in to the declaration, which is
/// usually in another file.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1414Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;
        using System.Collections.Generic;

        public sealed class SingleEnvironment { }
        public interface IItem<T> { }
        public interface IBinding<T> { }
        public sealed class BindingBuilder<T>
        {
            public IBinding<T> Memory() => null!;
        }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> Streamable() => this;
            public ItemAnchor<T, TEnv> Staged() => this;
            public ItemAnchor<T, TEnv> BulkImportable() => this;
            public ItemAnchor<T, TEnv> CheckExists() => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public abstract class CatalogAbstract
        {
            protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> item, string propertyName = "") => null!;
        }

        public sealed class InPlaceView<T> { }

        public static class ItemCapability
        {
            public const string BulkImportable = "BulkImportable";
        }

        [AttributeUsage(AttributeTargets.Parameter)]
        public sealed class DemandsCapabilityAttribute(string capability) : Attribute
        {
            public string Capability { get; } = capability;
        }

        public static class CatalogItemExtensions
        {
            public static object AsStream<TRow>(this IItem<IEnumerable<TRow>> item) => null!;
            public static InPlaceView<T> InPlace<T>(this IItem<T> item) => null!;
            public static IItem<T> Staging<T>(this IItem<T> item) => item;
        }

        public static class Transfers
        {
            public static object Import<T>(
                [DemandsCapability(ItemCapability.BulkImportable)] InPlaceView<T> target
            ) => null!;
        }
    }
    """;

  private static string Catalog(
    string orders,
    string totals = """Declare(Item.Of<IEnumerable<int>>("Totals").Bind(b => b.Memory()))"""
  ) =>
    $$"""
      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Catalog;

          public class Catalog : CatalogAbstract
          {
              public IItem<IEnumerable<int>> Orders =>
                  {{orders}};

              public IItem<IEnumerable<int>> Totals =>
                  {{totals}};
          }
      }
      """;

  private static string Reader(string name, string body) =>
    $$"""
      namespace TestProject
      {
          using Flowthru.Data.Catalog;

          public static class {{name}}
          {
              public static object Read(Catalog catalog) => {{body}};
          }
      }
      """;

  private static CSharpCodeFixTest<
    ViewWithoutOptInAnalyzer,
    Ft1414AddOptInFix,
    NUnit4Verifier
  > Test() => new() { CodeFixTestBehaviors = CodeFixTestBehaviors.SkipLocalDiagnosticCheck };

  [Test]
  public async Task TheOptIn_GoesRightAfterItemOf_InTheDeclarationsFile()
  {
    var test = Test();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""")
      )
    );
    test.TestState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "{|FT1414:catalog.Orders.AsStream()|}"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog(
          """Declare(Item.Of<IEnumerable<int>>("Orders").Streamable().Bind(b => b.Memory()))"""
        )
      )
    );
    test.FixedState.Sources.Add(("/0/Reader.cs", Reader("Reader", "catalog.Orders.AsStream()")));
    await test.RunAsync();
  }

  [Test]
  public async Task TheStagingItem_OfAnItemDeclaredWithoutStaged_GetsStaged()
  {
    var test = Test();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""")
      )
    );
    test.TestState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "{|FT1414:catalog.Orders.Staging()|}"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Staged().Bind(b => b.Memory()))""")
      )
    );
    test.FixedState.Sources.Add(("/0/Reader.cs", Reader("Reader", "catalog.Orders.Staging()")));
    await test.RunAsync();
  }

  [Test]
  public async Task AnInPlaceViewPassedToADemandingParameter_GetsTheDemandedOptIn()
  {
    var test = Test();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""")
      )
    );
    test.TestState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "Transfers.Import({|FT1414:catalog.Orders.InPlace()|})"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog(
          """Declare(Item.Of<IEnumerable<int>>("Orders").BulkImportable().Bind(b => b.Memory()))"""
        )
      )
    );
    test.FixedState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "Transfers.Import(catalog.Orders.InPlace())"))
    );
    await test.RunAsync();
  }

  [Test]
  public async Task AnInPlaceViewAnyInPlaceOptInWouldServe_GetsNoFix()
  {
    var test = Test();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""")
      )
    );
    test.TestState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "{|FT1414:catalog.Orders.InPlace()|}"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog("""Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""")
      )
    );
    test.FixedState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "{|FT1414:catalog.Orders.InPlace()|}"))
    );
    await test.RunAsync();
  }

  [Test]
  public async Task AMultiLineChain_GetsTheOptInOnItsOwnLine()
  {
    const string before = """
      Declare(
                          Item.Of<IEnumerable<int>>("Orders")
                              .CheckExists()
                              .Bind(b => b.Memory())
                      )
      """;
    const string after = """
      Declare(
                          Item.Of<IEnumerable<int>>("Orders")
                              .Streamable()
                              .CheckExists()
                              .Bind(b => b.Memory())
                      )
      """;
    var test = Test();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", Catalog(before)));
    test.TestState.Sources.Add(
      ("/0/Reader.cs", Reader("Reader", "{|FT1414:catalog.Orders.AsStream()|}"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", Catalog(after)));
    test.FixedState.Sources.Add(("/0/Reader.cs", Reader("Reader", "catalog.Orders.AsStream()")));
    await test.RunAsync();
  }

  [Test]
  public async Task FixAll_AddsEachItemsOptInOnce_HoweverManyViewsNeedIt()
  {
    Assert.That(
      new Ft1414AddOptInFix().GetFixAllProvider()?.GetSupportedFixAllScopes(),
      Does.Contain(FixAllScope.Solution)
    );
    const string orders = """Declare(Item.Of<IEnumerable<int>>("Orders").Bind(b => b.Memory()))""";
    const string totals = """Declare(Item.Of<IEnumerable<int>>("Totals").Bind(b => b.Memory()))""";
    var test = Test();
    test.NumberOfFixAllIterations = 1;
    // In-document scope fixes one reader file at a time.
    test.NumberOfFixAllInDocumentIterations = 2;
    test.NumberOfFixAllInProjectIterations = 1;
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", Catalog(orders, totals)));
    test.TestState.Sources.Add(("/0/A.cs", Reader("A", "{|FT1414:catalog.Orders.AsStream()|}")));
    test.TestState.Sources.Add(
      (
        "/0/B.cs",
        Reader("B", "({|FT1414:catalog.Orders.AsStream()|}, {|FT1414:catalog.Totals.AsStream()|})")
      )
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog(
          orders.Replace("\"Orders\")", "\"Orders\").Streamable()"),
          totals.Replace("\"Totals\")", "\"Totals\").Streamable()")
        )
      )
    );
    test.FixedState.Sources.Add(("/0/A.cs", Reader("A", "catalog.Orders.AsStream()")));
    test.FixedState.Sources.Add(
      ("/0/B.cs", Reader("B", "(catalog.Orders.AsStream(), catalog.Totals.AsStream())"))
    );
    test.BatchFixedState.Sources.AddRange(test.FixedState.Sources);
    await test.RunAsync();
  }
}
