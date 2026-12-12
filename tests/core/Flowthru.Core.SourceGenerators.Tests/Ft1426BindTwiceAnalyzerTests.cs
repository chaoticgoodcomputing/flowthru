using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT1426: a declaration that calls <c>.Bind(…)</c> on a chain already bound
/// is reported at build time, against the real item anchor, as the catalog
/// would throw when built.
/// </summary>
[TestFixture]
public class Ft1426BindTwiceAnalyzerTests
{
  private static async Task<IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic>> Analyze(
    string declaration
  ) => (
      await AnalyzerTestHarness.RunAsync(
        new BindTwiceAnalyzer(),
        $$"""
        using System.Collections.Generic;
        using Flowthru.Data.Catalog;

        namespace Shop;

        public sealed class Catalog : CatalogAbstract
        {
          public IItem<IEnumerable<string>> Orders => Declare({{declaration}});

          private static ItemAnchor<IEnumerable<string>, SingleEnvironment> Bound(string label) =>
            Item.Of<IEnumerable<string>>(label).Bind(b => b.Memory());

          private static ItemAnchor<IEnumerable<string>, SingleEnvironment> Raw(string label) =>
            Item.Of<IEnumerable<string>>(label).ReadOnly();

          public object Unrelated => new Other().Bind().Bind();
        }

        public sealed class Other
        {
          public Other Bind() => this;
        }
        """,
        typeof(CatalogAbstract).Assembly
      )
    ).Where("FT1426").ToList();

  [Test]
  public async Task ASecondBind_InTheChain_IsReported()
  {
    var diagnostics = await Analyze(
      "Item.Of<IEnumerable<string>>(\"Orders\").Bind(b => b.Memory()).CheckExists()"
        + ".Bind(b => b.Json().AtPath(\"orders.json\"))"
    );

    Assert.That(diagnostics, Has.Count.EqualTo(1));
    Assert.That(diagnostics[0].GetMessage(), Does.StartWith("Item 'Orders' calls .Bind(…) twice."));
  }

  [Test]
  public async Task ABind_AfterAHelperThatBinds_IsReported() =>
    Assert.That(await Analyze("Bound(\"Orders\").Bind(b => b.Memory())"), Has.Count.EqualTo(1));

  [Test]
  public async Task OneBind_AndAnotherLibrarysBind_AreNotReported()
  {
    Assert.That(
      await Analyze("Item.Of<IEnumerable<string>>(\"Orders\").ReadOnly().Bind(b => b.Memory())"),
      Is.Empty
    );
    Assert.That(await Analyze("Raw(\"Orders\").Bind(b => b.Memory())"), Is.Empty);
  }
}
