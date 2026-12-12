using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for FT1417 and its code fix: a capability opt-in after
/// <c>.Bind(…)</c> is reported, and moves to just before it.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1417Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;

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
            public ItemAnchor<T, TEnv> Transient() => this;
            public ItemAnchor<T, TEnv> Streamable() => this;
            public ItemAnchor<T, TEnv> Staged(Func<BindingBuilder<T>, IBinding<T>> bind) => this;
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

    namespace Elsewhere
    {
        public sealed class Builder
        {
            public Builder Bind() => this;
            public Builder Transient() => this;
        }
    }
    """;

  private static string Catalog(string orders) =>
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
          }
      }
      """;

  private static CSharpCodeFixTest<
    OptInAfterBindAnalyzer,
    Ft1417MoveOptInBeforeBindFix,
    NUnit4Verifier
  > Test(string before, string after)
  {
    var test =
      new CSharpCodeFixTest<OptInAfterBindAnalyzer, Ft1417MoveOptInBeforeBindFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", Catalog(before)));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", Catalog(after)));
    return test;
  }

  [Test]
  public async Task AnOptInAfterBind_MovesBeforeIt() =>
    await Test(
        "Item.Of<IEnumerable<int>>(\"Orders\").ReadOnly().Bind(b => b.Memory()).{|FT1417:Transient()|}",
        "Item.Of<IEnumerable<int>>(\"Orders\").ReadOnly().Transient().Bind(b => b.Memory())"
      )
      .RunAsync();

  [Test]
  public async Task SeveralOptInsAfterBind_MoveTogether_InTheirOrder_LeavingTheRestInPlace() =>
    await Test(
        "Item.Of<IEnumerable<int>>(\"Orders\").Bind(b => b.Memory()).{|FT1417:Transient()|}.CheckExists().{|FT1417:Staged(b => b.Memory())|}",
        "Item.Of<IEnumerable<int>>(\"Orders\").Transient().Staged(b => b.Memory()).Bind(b => b.Memory()).CheckExists()"
      )
      .RunAsync();

  [Test]
  public async Task AChainOnSeveralLines_KeepsOneCallPerLine() =>
    await Test(
        """
        Item.Of<IEnumerable<int>>("Orders")
                            .Bind(b => b.Memory())
                            .{|FT1417:Transient()|}
        """,
        """
        Item.Of<IEnumerable<int>>("Orders")
                            .Transient()
                            .Bind(b => b.Memory())
        """
      )
      .RunAsync();

  [Test]
  public async Task AnOptInBeforeBind_IsNotReported()
  {
    var test = Test(
      "Item.Of<IEnumerable<int>>(\"Orders\").Transient().Bind(b => b.Memory())",
      "Item.Of<IEnumerable<int>>(\"Orders\").Transient().Bind(b => b.Memory())"
    );
    await test.RunAsync();
  }

  [Test]
  public async Task AnOptInAfterAHelperThatBinds_IsReported_WithNoFix()
  {
    const string catalog = """
      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Catalog;

          public class Catalog : CatalogAbstract
          {
              public IItem<IEnumerable<int>> Orders => Declare(Bound("Orders").{|FT1417:Transient()|});

              private static ItemAnchor<IEnumerable<int>, SingleEnvironment> Bound(string label) =>
                  Item.Of<IEnumerable<int>>(label).Bind(b => b.Memory());
          }
      }
      """;
    var test =
      new CSharpCodeFixTest<OptInAfterBindAnalyzer, Ft1417MoveOptInBeforeBindFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", catalog));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", catalog));
    await test.RunAsync();
  }

  [Test]
  public async Task AnOptInAfterAHelperThatDoesntBind_IsNotReported()
  {
    var test = new CSharpAnalyzerTest<OptInAfterBindAnalyzer, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Catalog.cs",
        """
        namespace TestProject
        {
            using System.Collections.Generic;
            using Flowthru.Data.Catalog;

            public class Catalog : CatalogAbstract
            {
                public IItem<IEnumerable<int>> Orders =>
                    Declare(Raw("Orders").Transient().Bind(b => b.Memory()));

                private static ItemAnchor<IEnumerable<int>, SingleEnvironment> Raw(string label) =>
                    Item.Of<IEnumerable<int>>(label);
            }
        }
        """
      )
    );
    await test.RunAsync();
  }

  [Test]
  public async Task AnotherLibrarysBindAndTransient_AreNotReported()
  {
    var test = new CSharpAnalyzerTest<OptInAfterBindAnalyzer, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      (
        "/0/Other.cs",
        """
        namespace TestProject
        {
            public static class Use
            {
                public static object Build() => new Elsewhere.Builder().Bind().Transient();
            }
        }
        """
      )
    );
    await test.RunAsync();
  }
}
