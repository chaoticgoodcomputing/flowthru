using Flowthru.Core.SourceGenerators.Storage;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="StreamingTraitHonestyAnalyzer"/>, the <c>FT1201</c>
/// analyzer that enforces "implements <c>IFormatStreamReader&lt;TRow&gt;</c> ⇒
/// the format actually streams": a <c>DeserializeRows</c> body that
/// materialises the whole input fires, and the low-false-positive guards
/// (honest streaming readers, bounded metadata <c>ToList</c>, readers that
/// don't claim to stream) stay silent.
/// </summary>
[TestFixture]
public class Ft1201StreamingTraitHonestyTests
{
  // ── Stubs ─────────────────────────────────────────────────────────────
  //
  // Minimal stand-ins for the storage surface. The analyzer gates on the
  // IFormatStreamReader<TRow> interface by fully-qualified name and scans
  // DeserializeRows syntactically — so the stubs need no real
  // System.Text.Json / async-stream machinery.

  private const string Stubs = """
    namespace Flowthru.Data.Storage
    {
      public interface IFormatRowReader<TRow> { }

      public interface IFormatStreamReader<TRow> : IFormatRowReader<TRow> { }
    }

    namespace Sample
    {
      // Trailing-name match is all the analyzer needs for the JSON branch, so a
      // local stub named JsonSerializer stands in for System.Text.Json's.
      public static class JsonSerializer
      {
        public static System.Collections.Generic.IEnumerable<T> Deserialize<T>(System.IO.Stream s) =>
          System.Linq.Enumerable.Empty<T>();
        public static System.Collections.Generic.IEnumerable<T> DeserializeAsyncEnumerable<T>(System.IO.Stream s) =>
          System.Linq.Enumerable.Empty<T>();
      }

      public record Row(int Id);
    }
    """;

  // ── Honest streaming reader is silent ────────────────────────────────

  [Test]
  public async Task StreamingReader_YieldingIncrementally_Silent()
  {
    var consumer = """
      using System.Collections.Generic;
      using System.IO;
      using Flowthru.Data.Storage;

      namespace Sample;

      public sealed class HonestJsonSerializer : IFormatStreamReader<Row>
      {
        public IEnumerable<Row> DeserializeRows(Stream stream)
        {
          foreach (var r in JsonSerializer.DeserializeAsyncEnumerable<Row>(stream))
          {
            yield return r;
          }
        }
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new StreamingTraitHonestyAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where("FT1201").ToList(),
      Is.Empty,
      "An honest streaming reader (marker + incremental yield) must not fire FT1201."
    );
  }

  // ── Body honesty branch: whole-document JSON ─────────────────────────

  [Test]
  public async Task DeserializeRows_UsesWholeDocumentJsonDeserialize_FiresFt1201()
  {
    var consumer = """
      using System.Collections.Generic;
      using System.IO;
      using Flowthru.Data.Storage;

      namespace Sample;

      public sealed class BufferingJsonSerializer : IFormatStreamReader<Row>
      {
        public IEnumerable<Row> DeserializeRows(Stream stream)
        {
          // Dishonest: buffers the entire document, then yields.
          var all = JsonSerializer.Deserialize<Row>(stream);
          foreach (var r in all)
          {
            yield return r;
          }
        }
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new StreamingTraitHonestyAnalyzer(),
      new[] { Stubs, consumer }
    );

    var ft1201 = diags.Where("FT1201").ToList();
    Assert.That(ft1201, Is.Not.Empty);
    Assert.That(ft1201[0].GetMessage(), Does.Contain("JsonSerializer.Deserialize"));
  }

  // ── Body honesty branch: ToList over the input stream ────────────────

  [Test]
  public async Task DeserializeRows_MaterialisesInputStreamWithToList_FiresFt1201()
  {
    var consumer = """
      using System.Collections.Generic;
      using System.IO;
      using System.Linq;
      using Flowthru.Data.Storage;

      namespace Sample;

      public sealed class ToListSerializer : IFormatStreamReader<Row>
      {
        public IEnumerable<Row> DeserializeRows(Stream stream)
        {
          // Dishonest: drains the whole stream-derived enumerable into a List.
          var all = JsonSerializer.DeserializeAsyncEnumerable<Row>(stream).ToList();
          foreach (var r in all)
          {
            yield return r;
          }
        }
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new StreamingTraitHonestyAnalyzer(),
      new[] { Stubs, consumer }
    );

    var ft1201 = diags.Where("FT1201").ToList();
    Assert.That(ft1201, Is.Not.Empty);
    Assert.That(ft1201[0].GetMessage(), Does.Contain("ToList"));
  }

  // ── Low-false-positive guard: bounded ToList over metadata (Parquet shape) ──

  [Test]
  public async Task DeserializeRows_ToListOverMetadataNotStream_Silent()
  {
    // Mirrors ParquetFormatSerializer: a `.ToList()` over a small column-name
    // set (never the input stream). Must NOT fire — a false positive here would
    // break the Parquet build.
    var consumer = """
      using System.Collections.Generic;
      using System.IO;
      using System.Linq;
      using Flowthru.Data.Storage;

      namespace Sample;

      public sealed class RowGroupSerializer : IFormatStreamReader<Row>
      {
        public IEnumerable<Row> DeserializeRows(Stream stream)
        {
          var expected = new[] { "a", "b", "c" };
          var present = new HashSet<string> { "a", "b" };
          var missing = expected.Where(c => !present.Contains(c)).ToList();
          foreach (var r in JsonSerializer.DeserializeAsyncEnumerable<Row>(stream))
          {
            yield return r;
          }
        }
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new StreamingTraitHonestyAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where("FT1201").ToList(),
      Is.Empty,
      "A bounded ToList over metadata (not the input stream) must not fire FT1201."
    );
  }

  // ── No streaming claim: body is not policed ───────────────────────────

  [Test]
  public async Task BufferingBody_WithoutStreamReaderMarker_Silent()
  {
    var consumer = """
      using System.Collections.Generic;
      using System.IO;
      using Flowthru.Data.Storage;

      namespace Sample;

      public sealed class HonestlyBufferedSerializer : IFormatRowReader<Row>
      {
        // No IFormatStreamReader<Row>: it doesn't claim to stream, so buffering is legitimate.
        public IEnumerable<Row> DeserializeRows(Stream stream)
        {
          var all = JsonSerializer.Deserialize<Row>(stream);
          foreach (var r in all)
          {
            yield return r;
          }
        }
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new StreamingTraitHonestyAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where("FT1201").ToList(),
      Is.Empty,
      "A buffering reader that implements only IFormatRowReader<TRow> must not fire FT1201."
    );
  }

  [Test]
  public void SupportedDiagnostics_ExposesFt1201()
  {
    var analyzer = new StreamingTraitHonestyAnalyzer();
    Assert.That(analyzer.SupportedDiagnostics.Select(d => d.Id), Has.Member("FT1201"));
  }
}
