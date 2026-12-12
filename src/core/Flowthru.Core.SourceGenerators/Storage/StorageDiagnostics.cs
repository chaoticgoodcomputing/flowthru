using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Storage;

/// <summary>
/// Diagnostic descriptors for storage-format capability analyzers. Lives in
/// the <c>FT12xx</c> block of the <c>FT1xxx</c> capability-shape range —
/// structural correctness of a format serializer's declared capabilities —
/// parallel to <see cref="Step.StepDiagnostics"/> (step-extension shape) and
/// <see cref="Schema.SchemaGeneratorDiagnostics"/> (schema shape).
/// </summary>
public static class StorageDiagnostics
{
  private const string Category = "Flowthru.Storage";

  /// <summary>
  /// FT1201: a format serializer implements <c>IFormatStreamReader&lt;TRow&gt;</c>,
  /// the claim that it streams, but its <c>DeserializeRows</c> body
  /// materialises the whole input (a whole-document
  /// <c>JsonSerializer.Deserialize</c>/<c>DeserializeAsync</c> call, or a
  /// <c>ToList</c>/<c>ToListAsync</c>/<c>ToArray</c>/<c>ToArrayAsync</c> over the
  /// input stream) before yielding. The marker promises O(batch) memory; a
  /// materialising body breaks that promise silently.
  /// </summary>
  public static readonly DiagnosticDescriptor StreamingTraitDishonest =
    new(
      id: "FT1201",
      title: "Format claims to stream but materialises its input",
      messageFormat: "Format serializer '{0}': {1}",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "Implementing IFormatStreamReader<TRow> is a promise that DeserializeRows "
        + "yields rows incrementally in bounded (O(batch)) memory. This analyzer reports a "
        + "DeserializeRows body that materialises the whole input while making that promise. "
        + "Either make the read genuinely streaming, or implement only IFormatRowReader<TRow>."
    );

  /// <summary>
  /// FT1418: an adapter, medium or format still sets a <c>StorageTraits</c>
  /// member that is removed (<c>IsPersistent</c>, <c>CanStream</c>,
  /// <c>CanAppend</c>, <c>IsTransactional</c>). Nothing read them; each is
  /// evidence a binding declares now. The code fix deletes the assignment.
  /// </summary>
  public static readonly DiagnosticDescriptor StorageTraitRemoved =
    new(
      id: "FT1418",
      title: "Removed StorageTraits member",
      messageFormat: "StorageTraits.{0} is removed: {1}. Delete the assignment.",
      category: Category,
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true,
      description: "StorageTraits says only whether an adapter can be read and written. "
        + "Persistence is the medium half's IPersistentMedium, streaming is the binding's "
        + "IStreamableBinding<TRow> (and a format's IFormatStreamReader<TRow>), the write mode is "
        + "the binding's BindingTraits.WriteMode, and an all-or-nothing write is staging. The code "
        + "fix deletes the assignment, which changes no behavior: nothing read these members."
    );

  /// <summary>The removed members FT1418 reports, each with what replaces it.</summary>
  public static readonly ImmutableDictionary<string, string> RemovedStorageTraits =
    ImmutableDictionary.CreateRange(
      new[]
      {
        new KeyValuePair<string, string>(
          "IsPersistent",
          "persistence is the medium half's IPersistentMedium, which .Persistent() requires"
        ),
        new KeyValuePair<string, string>(
          "CanStream",
          "streaming is the binding's IStreamableBinding<TRow> (a format's "
            + "IFormatStreamReader<TRow>), which .Streamable() requires"
        ),
        new KeyValuePair<string, string>(
          "CanAppend",
          "the write mode is the binding's BindingTraits.WriteMode"
        ),
        new KeyValuePair<string, string>(
          "IsTransactional",
          "an all-or-nothing write is staging, which .Staged() requires"
        ),
      }
    );
}
