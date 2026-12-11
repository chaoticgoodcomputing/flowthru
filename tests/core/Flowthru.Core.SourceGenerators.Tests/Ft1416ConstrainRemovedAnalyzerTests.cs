using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT1416: a declaration that still calls the removed <c>.Constrain(…)</c> is
/// told what replaces it, against the real item anchor.
/// </summary>
[TestFixture]
public class Ft1416ConstrainRemovedAnalyzerTests
{
  private static async Task<IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic>> Analyze(
    string declaration
  ) =>
    (
      await AnalyzerTestHarness.RunAsync(
        new ConstrainRemovedAnalyzer(),
        $$"""
        using System.Collections.Generic;
        using Flowthru.Data.Catalog;

        namespace Shop;

        public sealed class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<string>> Orders => Declare({{declaration}});

          public object Unrelated => new Other().Constrain(i => i);
        }

        public sealed class Other
        {
          public Other Constrain(System.Func<int, int> f) => this;
        }
        """,
        typeof(CatalogAbstract).Assembly
      )
    )
      .Where("FT1416")
      .ToList();

  [Test]
  public async Task CanWriteFalse_IsToldToUseReadOnly()
  {
    var diagnostics = await Analyze(
      "Item.Of<IEnumerable<string>>(\"Orders\").Constrain(t => t with { CanWrite = false })"
        + ".Bind(b => b.Memory())"
    );

    Assert.That(diagnostics, Has.Count.EqualTo(1));
    Assert.That(
      diagnostics[0].GetMessage(),
      Is.EqualTo("Item 'Orders' calls .Constrain(…), which is removed. Use .ReadOnly() instead.")
    );
  }

  [Test]
  public async Task PersistenceAndStreaming_AreToldToUseTheOptIns() =>
    Assert.That(
      (
        await Analyze(
          "Item.Of<IEnumerable<string>>(\"Orders\")"
            + ".Constrain(t => t with { IsPersistent = true, CanStream = true, ReadCapacity = 2 })"
        )
      )
        .Single()
        .GetMessage(),
      Does.Contain("Use .Persistent().Streamable().MaxReaders(2) instead")
    );

  [Test]
  public async Task CanAppend_IsToldItHasNoReplacement() =>
    Assert.That(
      (
        await Analyze(
          "Item.Of<IEnumerable<string>>(\"Orders\").Constrain(t => t with { CanAppend = true })"
        )
      )
        .Single()
        .GetMessage(),
      Does.Contain("CanAppend = true has no replacement")
    );

  [Test]
  public async Task AConstrainThatBinds_IsSomeoneElses() =>
    Assert.That(
      await Analyze("Item.Of<IEnumerable<string>>(\"Orders\").Bind(b => b.Memory())"),
      Is.Empty
    );
}
