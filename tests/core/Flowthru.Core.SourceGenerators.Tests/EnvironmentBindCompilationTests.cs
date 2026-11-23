using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Design-time tests for ADR 0011's environment-switching <c>Bind</c>,
/// compiled against the real Flowthru.Core: it exists only on catalogs over a
/// closed environment type, its switch needs no discard arm, and a service
/// named with <c>Using&lt;TService&gt;()</c> flows into extension members
/// without explicit type arguments.
/// </summary>
[TestFixture]
public class EnvironmentBindCompilationTests
{
  private const string Header = """
    using System;
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;
    using Flowthru.Data.Storage;
    using static Sample.Deployment;

    namespace Sample;

    public abstract record Deployment : IClosedEnvironment
    {
      private Deployment() { }
      public sealed record Development : Deployment;
      public sealed record Staging : Deployment;
      public sealed record Production : Deployment;
    }

    public sealed class Database { }

    public static class StubStores
    {
      public static IBinding<T> Query<T, TService>(this ServiceBinding<T, TService> s)
        where T : notnull
        where TService : class => throw new NotImplementedException();
    }

    """;

  private static async Task<List<Diagnostic>> ErrorsAsync(
    string body,
    Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer? analyzer = null
  )
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      analyzer ?? new ExhaustiveClosedSumSuppressor(),
      Header + body,
      typeof(CatalogAbstract).Assembly
    );
    return diags.Where(d => d.Severity == DiagnosticSeverity.Error && !d.IsSuppressed).ToList();
  }

  private static string Render(IEnumerable<Diagnostic> diags) =>
    string.Join("\n", diags.Select(d => $"{d.Id}: {d.GetMessage()}"));

  [Test]
  public async Task SingleEnvironmentCatalog_OneArgumentBind_Compiles()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind(b => b.Memory()));
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task SingleEnvironmentCatalog_TwoArgumentBind_DoesNotCompile()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<int> Seed => Declare(Item.Of<int>("Seed").Bind((env, b) => b.Memory()));
      }
      """
    );

    // The only Bind left is the one-argument instance method.
    Assert.That(errors.Select(e => e.Id), Is.EqualTo(new[] { "CS1593" }), Render(errors));
  }

  [Test]
  public async Task CatalogOverSingleEnvironment_DoesNotCompile()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract<SingleEnvironment> { }
      """
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0311"), Render(errors));
  }

  [Test]
  public async Task EnvironmentCatalog_CompleteSwitchWithoutDiscard_Compiles()
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new ExhaustiveClosedSumSuppressor(),
      Header
        + """
        public sealed class Catalog : CatalogAbstract<Deployment>
        {
          public IItem<int> Seed => Declare(Item.Of<int>("Seed")
            .Bind((env, b) => env switch
            {
              Development => b.Memory(),
              Staging or Production => b.Using<Database>().Query(),
            }));
        }
        """,
      typeof(CatalogAbstract).Assembly
    );

    var unsuppressed = diags
      .Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed)
      .ToList();
    Assert.That(unsuppressed, Is.Empty, Render(unsuppressed));
  }

  [Test]
  public async Task EnvironmentCatalog_SwitchMissingACase_FiresFt0001()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract<Deployment>
      {
        public IItem<int> Seed => Declare(Item.Of<int>("Seed")
          .Bind((env, b) => env switch
          {
            Development => b.Memory(),
            Production => b.Using<Database>().Query(),
          }));
      }
      """,
      new ClosedSumExhaustivenessAnalyzer()
    );

    Assert.That(
      errors.Where(e => e.Id == "FT0001").Select(e => e.GetMessage()),
      Has.Some.Contains("Staging"),
      Render(errors)
    );
  }
}
