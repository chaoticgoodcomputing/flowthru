using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// One row of Flowthru's state table: a document Flowthru keeps in the
/// database (recorded metadata, a cache manifest) or the lock record beside
/// it. Mapped by <see cref="FlowthruStateModelBuilderExtensions.AddFlowthruState"/>;
/// read and written only by the EF Core document store
/// (<c>b.Json().Using&lt;TContext&gt;().EFCoreDocument(key)</c>).
/// </summary>
/// <remarks>
/// A document's row is keyed by its key (<c>metadata</c>); its lock record's
/// by the key with <c>.lock</c> appended. Every write sets a new
/// <see cref="Version"/>, which is the row's concurrency token.
/// </remarks>
public sealed class FlowthruStateDocument
{
  /// <summary>The longest key the table holds, <c>.lock</c> suffix included.</summary>
  public const int MaxKeyLength = 400;

  /// <summary>The document's key, or its lock record's (<c>metadata.lock</c>).</summary>
  public string Key { get; set; } = "";

  /// <summary>The document's text: the format's bytes as UTF-8, or the lock record.</summary>
  public string Content { get; set; } = "";

  /// <summary>A new opaque value on every write; the concurrency token.</summary>
  public string Version { get; set; } = "";
}

/// <summary>
/// Maps Flowthru's state table into a context's model:
/// <c>modelBuilder.AddFlowthruState()</c> in <c>OnModelCreating</c>.
/// </summary>
public static class FlowthruStateModelBuilderExtensions
{
  /// <summary>The table's name when none is given.</summary>
  public const string DefaultTable = "flowthru_state";

  /// <summary>
  /// Map Flowthru's state table (<see cref="FlowthruStateDocument"/>), so a
  /// binding over this context can keep Flowthru's state in the database:
  /// <c>b.Json().Using&lt;TContext&gt;().EFCoreDocument("metadata")</c>.
  /// </summary>
  /// <remarks>
  /// <para>
  /// The table is part of the model, so <c>dotnet ef migrations add</c>
  /// includes it. A context whose migrations create it owns it: Flowthru
  /// never creates or drops it. A context without migrations gets it from
  /// Flowthru, before the first operation that takes the state lock; in a
  /// PostgreSQL schema other than <c>public</c> that Flowthru creates,
  /// <c>flowthru clean --apply</c> may drop it.
  /// </para>
  /// <para>
  /// Columns: <c>Key</c> (primary key, at most
  /// <see cref="FlowthruStateDocument.MaxKeyLength"/> characters),
  /// <c>Content</c> (text) and <c>Version</c> (the concurrency token).
  /// </para>
  /// </remarks>
  /// <param name="modelBuilder">The context's model builder.</param>
  /// <param name="schema">The table's schema; <c>null</c> for the model's default.</param>
  /// <param name="table">The table's name.</param>
  public static ModelBuilder AddFlowthruState(
    this ModelBuilder modelBuilder,
    string? schema = null,
    string table = DefaultTable
  )
  {
    ArgumentNullException.ThrowIfNull(modelBuilder);
    ArgumentException.ThrowIfNullOrWhiteSpace(table);
    modelBuilder.Entity<FlowthruStateDocument>(entity =>
    {
      entity.ToTable(table, schema);
      entity.HasKey(d => d.Key);
      entity.Property(d => d.Key).HasMaxLength(FlowthruStateDocument.MaxKeyLength);
      entity.Property(d => d.Content).IsRequired();
      entity.Property(d => d.Version).IsRequired().HasMaxLength(32).IsConcurrencyToken();
    });
    return modelBuilder;
  }
}
