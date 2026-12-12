namespace Flowthru.State;

/// <summary>Which catalogs <c>flowthru migrate</c> migrates.</summary>
public abstract record MigrationScope
{
  private MigrationScope() { }

  /// <summary>
  /// Every catalog in the project, plus the documents no single catalog owns:
  /// the cache manifest, the host's recorded metadata for items no catalog
  /// declares, and every document an extension registered.
  /// </summary>
  public sealed record AllCatalogs : MigrationScope;

  /// <summary>
  /// Only these catalogs' recorded metadata, by catalog label, and the
  /// invalid marks of their items in a version 3 cache manifest.
  /// </summary>
  /// <param name="Labels">The catalogs' labels.</param>
  public sealed record Catalogs(IReadOnlyList<string> Labels) : MigrationScope;

  /// <summary>Every catalog in the project.</summary>
  public static MigrationScope All { get; } = new AllCatalogs();

  /// <summary>Only the catalogs labelled <paramref name="labels"/>.</summary>
  public static MigrationScope Of(params string[] labels) => new Catalogs(labels);
}

/// <summary>One document <c>flowthru migrate</c> upgrades, and how.</summary>
/// <param name="Document">The document's name, e.g. <c>flowthru.metadata</c>.</param>
/// <param name="Location">Where it's stored.</param>
/// <param name="FromVersion">Its stored schema version; <c>null</c> when it doesn't exist yet.</param>
/// <param name="ToVersion">The version it's written at.</param>
/// <param name="Steps">Each change, in the order it's made.</param>
public sealed record DocumentMigration(
  string Document,
  string Location,
  int? FromVersion,
  int ToVersion,
  IReadOnlyList<string> Steps
)
{
  /// <inheritdoc/>
  public override string ToString() =>
    $"{Document} at {Location}: {FromVersion?.ToString() ?? "new"} → {ToVersion} "
    + $"({string.Join("; ", Steps)})";
}

/// <summary>A document <c>flowthru migrate</c> can't upgrade, and why.</summary>
/// <param name="Document">The document's name.</param>
/// <param name="Location">Where it's stored.</param>
/// <param name="Reason">Why it can't be upgraded and what to do, as a sentence.</param>
public sealed record BlockedDocument(string Document, string Location, string Reason);

/// <summary>
/// What <c>flowthru migrate</c> would do, or did with <c>--apply</c>: each
/// document's upgrade, in the order they're written. Nothing is written while
/// any document is <see cref="Blocked"/>.
/// </summary>
/// <param name="Documents">The documents to upgrade, in write order.</param>
/// <param name="Blocked">The documents that can't be upgraded.</param>
/// <param name="Notes">What the plan leaves alone, and why.</param>
public sealed record MigrationPlan(
  IReadOnlyList<DocumentMigration> Documents,
  IReadOnlyList<BlockedDocument> Blocked,
  IReadOnlyList<string> Notes
)
{
  /// <summary><c>true</c> when there's nothing to upgrade and nothing blocked.</summary>
  public bool IsEmpty => Documents.Count == 0 && Blocked.Count == 0;
}
