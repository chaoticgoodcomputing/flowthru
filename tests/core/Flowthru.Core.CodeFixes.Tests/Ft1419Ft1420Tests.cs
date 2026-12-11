using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the recorded-metadata migrations: FT1419 adds <c>.Persistent()</c>
/// to the catalog item handed to <c>UseRecordedMetadataStorage</c> (through
/// FT1414's fix), and FT1420 rewrites a <c>BindRecordedMetadata</c> override's
/// return type to the persistent binding.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1419Ft1420Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
        using System;

        public sealed class SingleEnvironment { }
        public interface IItem<T> { }
        public interface IBinding<T> { }
        public interface IBinding<T, out TFormat, out TMedium> : IBinding<T> { }
        public interface IPersistentMedium { }
        public sealed class BindingBuilder<T>
        {
            public IBinding<T, object, IPersistentMedium> File() => null!;
        }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> Persistent() => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder<T>, IBinding<T>> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public abstract class CatalogAbstract
        {
            protected IItem<T> Declare<T, TEnv>(ItemAnchor<T, TEnv> item, string propertyName = "") => null!;
            protected virtual IBinding<Flowthru.State.RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
                BindingBuilder<Flowthru.State.RecordedMetadata> b
            ) => null;
        }
    }

    namespace Flowthru.State
    {
        public sealed record RecordedMetadata;
    }

    namespace Flowthru.Hosting
    {
        using System;
        using Flowthru.Data.Catalog;
        using Flowthru.State;

        public interface IFlowthruBuilder { }

        public static class FlowthruBuilderExtensions
        {
            public static IFlowthruBuilder UseRecordedMetadataStorage(
                this IFlowthruBuilder builder,
                Func<IServiceProvider, IItem<RecordedMetadata>> item
            ) => builder;
        }
    }
    """;

  private static string StateCatalog(string optIns) =>
    $$"""
      namespace TestProject
      {
          using Flowthru.Data.Catalog;
          using Flowthru.State;

          public class StateCatalog : CatalogAbstract
          {
              public IItem<RecordedMetadata> Metadata =>
                  Declare(Item.Of<RecordedMetadata>("State.Metadata"){{optIns}}.Bind(b => b.File()));
          }
      }
      """;

  private const string Wiring = """
    namespace TestProject
    {
        using System;
        using Flowthru.Hosting;

        public static class Wiring
        {
            public static void Configure(IFlowthruBuilder b, StateCatalog state) =>
                b.UseRecordedMetadataStorage(_ => {|FT1419:state.Metadata|});
        }
    }
    """;

  [Test]
  public async Task RecordedMetadataNotDeclaredPersistent_GetsTheOptIn()
  {
    var test = new CSharpCodeFixTest<
      RecordedMetadataPersistenceAnalyzer,
      Ft1414AddOptInFix,
      NUnit4Verifier
    >
    {
      CodeFixTestBehaviors = CodeFixTestBehaviors.SkipLocalDiagnosticCheck,
    };
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/StateCatalog.cs", StateCatalog("")));
    test.TestState.Sources.Add(("/0/Wiring.cs", Wiring));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/StateCatalog.cs", StateCatalog(".Persistent()")));
    test.FixedState.Sources.Add(("/0/Wiring.cs", Wiring.Replace("{|FT1419:", "").Replace("|}", "")));

    await test.RunAsync();
  }

  [Test]
  public async Task RecordedMetadataDeclaredPersistent_IsQuiet()
  {
    var test = new CSharpAnalyzerTest<RecordedMetadataPersistenceAnalyzer, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/StateCatalog.cs", StateCatalog(".Persistent()")));
    test.TestState.Sources.Add(
      ("/0/Wiring.cs", Wiring.Replace("{|FT1419:", "").Replace("|}", ""))
    );

    await test.RunAsync();
  }

  private static string Override(string returnType, string name = "BindRecordedMetadata") =>
    $$"""
      namespace TestProject
      {
          using Flowthru.Data.Catalog;
          using Flowthru.State;

          public class Catalog : CatalogAbstract
          {
              protected override {{returnType}} {{name}}(
                  BindingBuilder<RecordedMetadata> b
              ) => b.File();
          }
      }
      """;

  private static CSharpCodeFixTest<
    RecordedMetadataBindingAnalyzer,
    Ft1420TypeRecordedMetadataBindingFix,
    NUnit4Verifier
  > Ft1420(string before, string after)
  {
    var test =
      new CSharpCodeFixTest<
        RecordedMetadataBindingAnalyzer,
        Ft1420TypeRecordedMetadataBindingFix,
        NUnit4Verifier
      >();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      ("/0/Catalog.cs", Override(before, "{|CS0508:BindRecordedMetadata|}"))
    );
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", Override(after)));
    return test;
  }

  [Test]
  public async Task AnUntypedOverride_ReturnsThePersistentBinding() =>
    await Ft1420(
        "{|FT1420:IBinding<RecordedMetadata>?|}",
        "IBinding<RecordedMetadata, object, IPersistentMedium>?"
      )
      .RunAsync();

  [Test]
  public async Task AQualifiedOverride_StaysQualified() =>
    await Ft1420(
        "{|FT1420:Flowthru.Data.Catalog.IBinding<RecordedMetadata>?|}",
        "Flowthru.Data.Catalog.IBinding<RecordedMetadata, object, Flowthru.Data.Catalog.IPersistentMedium>?"
      )
      .RunAsync();

  [Test]
  public async Task ATypedOverride_IsQuiet()
  {
    var test = new CSharpAnalyzerTest<RecordedMetadataBindingAnalyzer, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(
      ("/0/Catalog.cs", Override("IBinding<RecordedMetadata, object, IPersistentMedium>?"))
    );

    await test.RunAsync();
  }
}
