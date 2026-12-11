using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1416 code fix: a removed <c>.Constrain(t =&gt; t with { … })</c>
/// becomes the restrictions that replace it, in place, and the opt-ins that
/// replace it, right after <c>Item.Of</c>.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1416Tests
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
            public ItemAnchor<T, TEnv> ReadOnly() => this;
            public ItemAnchor<T, TEnv> WriteOnly() => this;
            public ItemAnchor<T, TEnv> MaxWriters(int writers) => this;
            public ItemAnchor<T, TEnv> MaxReaders(int readers) => this;
            public ItemAnchor<T, TEnv> Persistent() => this;
            public ItemAnchor<T, TEnv> Streamable() => this;
            public ItemAnchor<T, TEnv> CheckExists() => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public abstract class CatalogAbstract
        {
            protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> item) => null!;
        }
    }
    """;

  private static string Catalog(string orders, string totals = "Item.Of<int>(\"Totals\")") =>
    $$"""
      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Catalog;

          public class Catalog : CatalogAbstract
          {
              public IItem<IEnumerable<int>> Orders =>
                  Declare(
                      {{orders}}
                  );

              public IItem<int> Totals => Declare({{totals}});
          }
      }
      """;

  /// <summary>The removed call as written, marked for FT1416 and the compiler's CS1061.</summary>
  private static string Removed(string with) =>
    $"{{|FT1416:{{|CS1061:Constrain|}}(t => t with {{ {with} }})|}}";

  private static CSharpCodeFixTest<
    ConstrainRemovedAnalyzer,
    Ft1416ReplaceConstrainFix,
    NUnit4Verifier
  > Test(
    string before,
    string after,
    string totalsBefore = "Item.Of<int>(\"Totals\")",
    string totalsAfter = "Item.Of<int>(\"Totals\")"
  )
  {
    var test =
      new CSharpCodeFixTest<ConstrainRemovedAnalyzer, Ft1416ReplaceConstrainFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", Catalog(before, totalsBefore)));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", Catalog(after, totalsAfter)));
    return test;
  }

  [Test]
  public async Task CanWriteFalse_BecomesReadOnly_InPlace() =>
    await Test(
        $"Item.Of<IEnumerable<int>>(\"Orders\").CheckExists().{Removed("CanWrite = false")}.Bind(b => b.Memory())",
        "Item.Of<IEnumerable<int>>(\"Orders\").CheckExists().ReadOnly().Bind(b => b.Memory())"
      )
      .RunAsync();

  [Test]
  public async Task Capacities_BecomeCeilings_AndCanReadFalse_BecomesWriteOnly() =>
    await Test(
        $"Item.Of<IEnumerable<int>>(\"Orders\").{Removed("CanRead = false, WriteCapacity = 1, ReadCapacity = 4")}",
        "Item.Of<IEnumerable<int>>(\"Orders\").WriteOnly().MaxWriters(1).MaxReaders(4)"
      )
      .RunAsync();

  [Test]
  public async Task OptIns_GoRightAfterItemOf_BeforeTheBind() =>
    await Test(
        $"Item.Of<IEnumerable<int>>(\"Orders\").Bind(b => b.Memory()).{Removed("IsPersistent = true, CanStream = true, CanWrite = false")}",
        "Item.Of<IEnumerable<int>>(\"Orders\").Persistent().Streamable().Bind(b => b.Memory()).ReadOnly()"
      )
      .RunAsync();

  [Test]
  public async Task ACallThatAsksForNothing_IsRemoved_WithItsLineBreak()
  {
    var test =
      new CSharpCodeFixTest<ConstrainRemovedAnalyzer, Ft1416ReplaceConstrainFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog(
          $"""
          Item.Of<IEnumerable<int>>("Orders")
                          .{Removed("CanWrite = true, IsTransactional = false")}
                          .Bind(b => b.Memory())
          """
        )
      )
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(
      (
        "/0/Catalog.cs",
        Catalog(
          """
          Item.Of<IEnumerable<int>>("Orders")
                          .Bind(b => b.Memory())
          """
        )
      )
    );
    await test.RunAsync();
  }

  [Test]
  public async Task FixAll_RewritesEveryDeclaration_InOnePass()
  {
    var test = Test(
      $"Item.Of<IEnumerable<int>>(\"Orders\").{Removed("CanWrite = false")}",
      "Item.Of<IEnumerable<int>>(\"Orders\").ReadOnly()",
      $"Item.Of<int>(\"Totals\").{Removed("IsPersistent = true")}",
      "Item.Of<int>(\"Totals\").Persistent()"
    );
    test.NumberOfFixAllIterations = 1;
    await test.RunAsync();
  }

  [TestCase("CanAppend = true")]
  [TestCase("IsTransactional = true")]
  [TestCase("CanWrite = Settings.Writable")]
  public async Task AnAssignmentWithNoReplacement_GetsNoFix(string with)
  {
    var test =
      new CSharpCodeFixTest<ConstrainRemovedAnalyzer, Ft1416ReplaceConstrainFix, NUnit4Verifier>();
    var source = Catalog($"Item.Of<IEnumerable<int>>(\"Orders\").{Removed(with)}");
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", source));
    test.TestState.Sources.Add(
      (
        "/0/Settings.cs",
        "namespace TestProject { static class Settings { public const bool Writable = false; } }"
      )
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", source));
    test.FixedState.Sources.Add(
      (
        "/0/Settings.cs",
        "namespace TestProject { static class Settings { public const bool Writable = false; } }"
      )
    );
    await test.RunAsync();
  }
}
