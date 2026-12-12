using System.Reflection;
using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT0001 and the CS8509 suppressor count an environment type's cases the
/// same way <c>CatalogAbstract&lt;TEnv&gt;</c> selects them at run time. The
/// sample environment types below are compiled once: the analyzer reads the
/// symbols, and the runtime reads the loaded types.
/// </summary>
[TestFixture]
public class EnvironmentCaseAgreementTests
{
  private const string Samples = """
    using Flowthru.Data.Catalog;

    namespace Sample;

    public abstract record SealedRecords : IClosedEnvironment
    {
      private SealedRecords() { }
      public sealed record Development : SealedRecords;
      public sealed record Production : SealedRecords;
    }

    public abstract record UnsealedRecord : IClosedEnvironment
    {
      private UnsealedRecord() { }
      public sealed record Development : UnsealedRecord;
      public record Staging : UnsealedRecord;
      public sealed record Production : UnsealedRecord;
    }

    public abstract class Classes : IClosedEnvironment
    {
      private Classes() { }
      public sealed class Development : Classes { }
      public class Production : Classes { }
    }

    public abstract record OneCase : IClosedEnvironment
    {
      private OneCase() { }
      public sealed record Development : OneCase;
    }

    // An abstract intermediate is not a case, but what derives from it is;
    // a nested helper that doesn't derive, and a type nested one level
    // further down, are not.
    public abstract record Layered : IClosedEnvironment
    {
      private Layered() { }
      public abstract record Cloud : Layered
      {
        public sealed record Nested : Cloud;
      }
      public sealed record Staging : Cloud;
      public sealed record Production : Cloud;
      public sealed record Development : Layered;
      public sealed class Helper { }
    }

    public interface IInterfaceEnvironment : IClosedEnvironment
    {
      public sealed class Development : IInterfaceEnvironment { }
      public class Production : IInterfaceEnvironment { }
    }
    """;

  private static readonly string[] EnvironmentTypes =
  [
    "Sample.SealedRecords",
    "Sample.UnsealedRecord",
    "Sample.Classes",
    "Sample.OneCase",
    "Sample.Layered",
    "Sample.IInterfaceEnvironment",
  ];

  private Compilation _compilation = null!;
  private Assembly _assembly = null!;

  [OneTimeSetUp]
  public void Compile()
  {
    _compilation = AnalyzerTestHarness.CreateCompilation(
      [Samples],
      [typeof(CatalogAbstract).Assembly]
    );
    using var stream = new MemoryStream();
    var emitted = _compilation.Emit(stream);
    Assert.That(
      emitted.Success,
      Is.True,
      string.Join("\n", emitted.Diagnostics.Select(d => d.ToString()))
    );
    _assembly = Assembly.Load(stream.ToArray());
  }

  [TestCaseSource(nameof(EnvironmentTypes))]
  public void TheAnalyzerAndTheRuntime_CountTheSameCases(string environmentType)
  {
    var symbol = _compilation.GetTypeByMetadataName(environmentType)!;
    var analyzer = ClosedSum.Cases(symbol).Select(c => c.Name).OrderBy(n => n).ToList();

    var type = _assembly.GetType(environmentType)!;
    var names = typeof(CatalogAbstract<>)
      .MakeGenericType(type)
      .GetProperty(nameof(CatalogAbstract<IClosedEnvironment>.EnvironmentNames))!
      .GetValue(null);
    var runtime = ((IReadOnlyList<string>)names!).OrderBy(n => n).ToList();

    Assert.That(runtime, Is.Not.Empty);
    Assert.That(analyzer, Is.EqualTo(runtime));
  }

  [Test]
  public void TheLayeredSample_CountsIndirectCasesOnly()
  {
    // Pins the sample itself, so the agreement above isn't vacuous.
    var symbol = _compilation.GetTypeByMetadataName("Sample.Layered")!;
    Assert.That(
      ClosedSum.Cases(symbol).Select(c => c.Name),
      Is.EquivalentTo(new[] { "Staging", "Production", "Development" })
    );
  }
}
