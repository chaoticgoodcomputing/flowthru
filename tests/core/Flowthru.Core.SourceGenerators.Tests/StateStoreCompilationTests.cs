using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Design-time tests, compiled against the real Flowthru.Core: recorded
/// metadata holds what no run can regenerate, so its binding overloads take
/// only bindings whose medium half persists, and a memory binding is a
/// compile error there. The cache manifest can be rebuilt, so its overload
/// still takes memory.
/// </summary>
[TestFixture]
public class StateStoreCompilationTests
{
  private const string Header = """
    using System;
    using System.Collections.Generic;
    using Flowthru.Caching;
    using Flowthru.Data.Catalog;
    using Flowthru.Hosting;
    using Flowthru.State;

    namespace Sample;

    """;

  private static async Task<List<Diagnostic>> ErrorsAsync(string body)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new ExhaustiveClosedSumSuppressor(),
      Header + body,
      typeof(CatalogAbstract).Assembly,
      typeof(IServiceCollection).Assembly,
      System.Reflection.Assembly.Load("System.ComponentModel")
    );
    return diags.Where(d => d.Severity == DiagnosticSeverity.Error && !d.IsSuppressed).ToList();
  }

  private static string Render(IEnumerable<Diagnostic> diags) =>
    string.Join("\n", diags.Select(d => $"{d.Id}: {d.GetMessage()}"));

  [Test]
  public async Task TheHostsRecordedMetadata_OnALocalFile_Compiles()
  {
    var errors = await ErrorsAsync(
      """
      public static class Wiring
      {
        public static void Configure(IFlowthruBuilder b) =>
          b.UseRecordedMetadataStorage(m => m.Json().AtPath("state/metadata.json"));
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task TheHostsRecordedMetadata_InMemory_DoesNotCompile()
  {
    var errors = await ErrorsAsync(
      """
      public static class Wiring
      {
        public static void Configure(IFlowthruBuilder b) =>
          b.UseRecordedMetadataStorage(m => m.Memory());
      }
      """
    );

    Assert.That(errors, Is.Not.Empty);
    Assert.That(Render(errors), Does.Contain("MemoryBinding"), Render(errors));
  }

  [Test]
  public async Task TheCacheManifest_InMemory_StillCompiles()
  {
    var errors = await ErrorsAsync(
      """
      public static class Wiring
      {
        public static void Configure(IFlowthruBuilder b) =>
          b.UseCacheStorage(c => c.Memory());
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task ACatalogsRecordedMetadata_OnALocalFile_Compiles()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        protected override IBinding<RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
          BindingBuilder<RecordedMetadata> b
        ) => b.Json().AtPath("state/catalog-metadata.json");
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task ACatalogsRecordedMetadata_InMemory_DoesNotCompile()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        protected override IBinding<RecordedMetadata, object, IPersistentMedium>? BindRecordedMetadata(
          BindingBuilder<RecordedMetadata> b
        ) => b.Memory();
      }
      """
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0029"), Render(errors));
  }
}
