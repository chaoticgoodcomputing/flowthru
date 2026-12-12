using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A document in Flowthru's state table, as the location of a file binding:
/// <c>b.Json().Using&lt;MyDb&gt;().EFCoreDocument("metadata")</c>. One row
/// holds the format's bytes as text, so they must be UTF-8 without NUL: a write
/// of other bytes (a binary format's) fails, naming the document. Inspecting
/// it performs no I/O.
/// </summary>
/// <remarks>
/// <para>
/// It is how a host keeps Flowthru's own state (recorded metadata, the cache
/// manifest) in the database its catalogs already use. The context maps the
/// table with <c>modelBuilder.AddFlowthruState()</c>; a context that doesn't
/// is refused before the run (FT3034), and so is one on the EF Core InMemory
/// provider, which keeps nothing.
/// </para>
/// <para>
/// A document persists, can be written, and holds a state lock in a sibling
/// row, so recorded metadata can be bound to it. It can't stage a write.
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: <c>Key</c>. The
/// context's factory comes from the host's services
/// (<c>services.AddDbContextFactory&lt;TContext&gt;(…)</c>).
/// </para>
/// </remarks>
/// <typeparam name="TContext">The EF Core context whose model maps the state table.</typeparam>
public sealed record EFCoreDocumentMedium<TContext>
  : Medium<EFCoreDocumentMedium<TContext>>,
    IWritableMedium,
    IPersistentMedium
  where TContext : DbContext
{
  /// <summary>Configuration key of <see cref="Key"/>.</summary>
  public const string KeyKey = "Key";

  /// <summary>The document <paramref name="key"/> in <typeparamref name="TContext"/>'s state table.</summary>
  /// <exception cref="ArgumentException">The key is blank, or longer than the table holds.</exception>
  public EFCoreDocumentMedium(string key) => Key = Checked(key);

  /// <summary>The document's key (<c>metadata</c>).</summary>
  public string Key { get; private init; }

  /// <inheritdoc/>
  protected override EFCoreDocumentMedium<TContext> Self => this;

  /// <inheritdoc/>
  public override string Location => $"efcore://{typeof(TContext).Name}/{Key}";

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string> { [KeyKey] = Key };

  /// <inheritdoc/>
  public override IReadOnlyList<string> AcceptedKeys => [KeyKey];

  /// <inheritdoc/>
  public override EFCoreDocumentMedium<TContext> WithValues(
    IReadOnlyDictionary<string, string> values
  )
  {
    ArgumentNullException.ThrowIfNull(values);
    if (!values.TryGetValue(KeyKey, out var key))
      return this;
    if (string.IsNullOrWhiteSpace(key))
      throw BindingValues.Malformed(KeyKey, key, "a non-blank key");
    return this with { Key = Checked(key) };
  }

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">The host registered no factory for <typeparamref name="TContext"/>.</exception>
  public override IStorageMedium CreateMedium(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var factory = context.RequireService<IDbContextFactory<TContext>>(
      $"Register it with services.AddDbContextFactory<{typeof(TContext).Name}>(…)."
    );
    return EFCoreDocumentStore.Create(factory.CreateDbContext, Key);
  }

  private static string Checked(string key)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(key);
    if (key.Length + ".lock".Length > FlowthruStateDocument.MaxKeyLength)
      throw new ArgumentException(
        $"A state document's key is at most {FlowthruStateDocument.MaxKeyLength - ".lock".Length} "
          + "characters, so its lock record's key fits too.",
        nameof(key)
      );
    return key;
  }
}

/// <summary>
/// The EF Core document entry point after <c>.Using&lt;TContext&gt;()</c> on a
/// file format: <c>b.Json().Using&lt;MyDb&gt;().EFCoreDocument("metadata")</c>.
/// </summary>
public static class EFCoreDocumentExtensions
{
  /// <summary>
  /// Store the value as the document <paramref name="key"/> in
  /// <typeparamref name="TContext"/>'s state table
  /// (<c>modelBuilder.AddFlowthruState()</c>).
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="key"/> is blank or too long.</exception>
  public static FileBinding<T, TFormat, EFCoreDocumentMedium<TContext>> EFCoreDocument<
    T,
    TFormat,
    TContext
  >(this ServiceMedium<T, TFormat, TContext> service, string key)
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
    where TContext : DbContext
  {
    ArgumentNullException.ThrowIfNull(service);
    return service.On(new EFCoreDocumentMedium<TContext>(key));
  }
}
