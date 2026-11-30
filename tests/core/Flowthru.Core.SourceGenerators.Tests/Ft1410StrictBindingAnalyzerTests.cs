using Flowthru.Core.SourceGenerators.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="StrictBindingAnalyzer"/>, the <c>FT1410</c> analyzer.
/// ADR 0011: a catalog in strict mode (<c>RequireExplicitBindings =&gt; true</c>)
/// makes an item declared without <c>.Bind(…)</c> a build error.
/// </summary>
[TestFixture]
public class Ft1410StrictBindingAnalyzerTests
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

      public static class EnvironmentBinding
      {
        public static ItemAnchor<T, TEnv> Bind<T, TEnv>(
          this ItemAnchor<T, TEnv> anchor,
          Func<TEnv, BindingBuilder<T>, IBinding<T>> bind
        ) => anchor;
      }

      public static class Item
      {
        public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
      }

      public sealed class EnvironmentItem<TEnv>
      {
        public static EnvironmentItem<TEnv> Instance { get; } = new();
        public ItemAnchor<T, TEnv> Of<T>(string label) => new();
      }

      public abstract class CatalogAbstract
      {
        protected virtual bool RequireExplicitBindings => false;
        protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> item, string propertyName = "") => null!;
      }

      public abstract class CatalogAbstract<TEnv> : CatalogAbstract
      {
        protected static EnvironmentItem<TEnv> Item => EnvironmentItem<TEnv>.Instance;
      }
    }
    """;

  private static async Task<List<Microsoft.CodeAnalysis.Diagnostic>> Ft1410(params string[] sources)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new StrictBindingAnalyzer(),
      new[] { Stubs }.Concat(sources)
    );
    Assert.That(
      diags.Where(d =>
        d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Id.StartsWith("CS")
      ),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1410").ToList();
  }

  private static string StrictCatalog(string body, string strictness = "=> true;") =>
    $$"""
      using Flowthru.Data.Catalog;

      public class Catalog : CatalogAbstract
      {
        protected override bool RequireExplicitBindings {{strictness}}
        public IItem<int> Declared => Declare({{body}});
      }
      """;

  [TestCase("""Item.Of<int>("Count")""")]
  [TestCase(
    """Item.Of<int>("Count").Check(condition: c => c > 0, label: "count should be positive")"""
  )]
  public async Task AnItemWithNoBind_InAStrictCatalog_FiresFt1410(string body)
  {
    var diags = await Ft1410(StrictCatalog(body));

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Severity, Is.EqualTo(Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    Assert.That(diags[0].GetMessage(), Does.Contain("Count"));
  }

  [Test]
  public async Task TheDiagnostic_SitsOnTheItemOfCall()
  {
    var diags = await Ft1410(StrictCatalog("""Item.Of<int>("Count").Check(c => c > 0, "x")"""));

    var span = diags.Single().Location.SourceSpan;
    var text = diags.Single().Location.SourceTree!.ToString().Substring(span.Start, span.Length);
    Assert.That(text, Is.EqualTo("""Item.Of<int>("Count")"""));
  }

  [TestCase("""Item.Of<int>("Count").Bind(b => b.Memory())""")]
  [TestCase("""Item.Of<int>("Count").Bind(b => b.Memory()).Check(c => c > 0, "x")""")]
  [TestCase("""Item.Of<int>("Count").Check(c => c > 0, "x").Bind(b => b.Memory())""")]
  [TestCase("""Item.Of<int>("Count").Bind((env, b) => b.Memory())""")]
  public async Task AnItemWithABind_IsQuiet(string body)
  {
    Assert.That(await Ft1410(StrictCatalog(body)), Is.Empty);
  }

  [Test]
  public async Task AnAnchorBuiltElsewhere_IsQuiet_TheRuntimeCheckCoversIt()
  {
    var source = """
      using Flowthru.Data.Catalog;

      public class Catalog : CatalogAbstract
      {
        protected override bool RequireExplicitBindings => true;
        private static ItemAnchor<int, SingleEnvironment> Anchor() => Item.Of<int>("Count");
        public IItem<int> Declared => Declare(Anchor());
      }
      """;

    Assert.That(await Ft1410(source), Is.Empty);
  }

  [TestCase("=> false;")]
  [TestCase("=> System.DateTime.Now.Second > 30;")]
  public async Task ACatalogThatIsNotStrict_IsQuiet(string strictness)
  {
    Assert.That(await Ft1410(StrictCatalog("""Item.Of<int>("Count")""", strictness)), Is.Empty);
  }

  [Test]
  public async Task ACatalogThatDoesNotOverride_IsQuiet()
  {
    var source = """
      using Flowthru.Data.Catalog;

      public class Catalog : CatalogAbstract
      {
        public IItem<int> Declared => Declare(Item.Of<int>("Count"));
      }
      """;

    Assert.That(await Ft1410(source), Is.Empty);
  }

  [Test]
  public async Task ABlockBodiedOverride_IsStrict()
  {
    var diags = await Ft1410(
      StrictCatalog("""Item.Of<int>("Count")""", "{ get { return true; } }")
    );

    Assert.That(diags, Has.Count.EqualTo(1));
  }

  [Test]
  public async Task ASubclassOfAStrictCatalog_IsStrict()
  {
    var source = """
      using Flowthru.Data.Catalog;

      public abstract class StrictBase : CatalogAbstract
      {
        protected override bool RequireExplicitBindings => true;
      }

      public class Catalog : StrictBase
      {
        public IItem<int> Declared => Declare(Item.Of<int>("Count"));
      }
      """;

    Assert.That(await Ft1410(source), Has.Count.EqualTo(1));
  }

  [Test]
  public async Task ASubclassThatTurnsStrictModeOff_IsQuiet()
  {
    var source = """
      using Flowthru.Data.Catalog;

      public abstract class StrictBase : CatalogAbstract
      {
        protected override bool RequireExplicitBindings => true;
      }

      public class Catalog : StrictBase
      {
        protected override bool RequireExplicitBindings => false;
        public IItem<int> Declared => Declare(Item.Of<int>("Count"));
      }
      """;

    Assert.That(await Ft1410(source), Is.Empty);
  }

  [Test]
  public async Task AStrictMultiEnvironmentCatalog_FiresFt1410()
  {
    var source = """
      using Flowthru.Data.Catalog;

      public abstract record Deployment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
      }

      public class Catalog : CatalogAbstract<Deployment>
      {
        protected override bool RequireExplicitBindings => true;
        public IItem<int> Declared => Declare(Item.Of<int>("Count"));
        public IItem<int> Bound => Declare(Item.Of<int>("Bound").Bind((env, b) => b.Memory()));
      }
      """;

    var diags = await Ft1410(source);

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("Count"));
  }
}
