using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1410 code fix: an item with no <c>.Bind</c> in a strict
/// catalog gets an explicit <c>.Bind(b =&gt; b.Memory())</c>, so the author
/// sees and can change the binding it was getting implicitly.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1410Tests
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
            public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label) => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public abstract class CatalogAbstract
        {
            protected virtual bool RequireExplicitBindings => false;
            protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> item, string propertyName = "") => null!;
        }
    }
    """;

  private static string Consumer(string declaration) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using Flowthru.Data.Catalog;

          public class Catalog : CatalogAbstract
          {
              protected override bool RequireExplicitBindings => true;

              public IItem<int> Count =>
                  {{declaration}};
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<StrictBindingAnalyzer, Ft1410AddBindFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task AnUnboundItem_GetsAnExplicitMemoryBinding()
  {
    await Verify(
      Consumer("""Declare({|FT1410:Item.Of<int>("Count")|})"""),
      Consumer("""Declare(Item.Of<int>("Count").Bind(b => b.Memory()))""")
    );
  }

  [Test]
  public async Task TheBind_GoesAtTheEndOfAOneLineChain()
  {
    await Verify(
      Consumer(
        """Declare({|FT1410:Item.Of<int>("Count")|}.Check(condition: c => c > 0, label: "x"))"""
      ),
      Consumer(
        """Declare(Item.Of<int>("Count").Check(condition: c => c > 0, label: "x").Bind(b => b.Memory()))"""
      )
    );
  }

  [Test]
  public async Task AMultiLineChain_GetsTheBindOnItsOwnLine()
  {
    await Verify(
      Consumer(
        """
        Declare(
                          {|FT1410:Item.Of<int>("Count")|}
                              .Check(condition: c => c > 0, label: "x")
                      )
        """
      ),
      Consumer(
        """
        Declare(
                          Item.Of<int>("Count")
                              .Check(condition: c => c > 0, label: "x")
                              .Bind(b => b.Memory())
                      )
        """
      )
    );
  }
}
