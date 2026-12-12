using System.Text.RegularExpressions;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Base record for a <b>medium</b>: the half of a file binding that says where
/// the bytes live (a local file, an object store, a web server), as plain
/// data. A file format (<see cref="FileFormat{T, TSelf}"/>) supplies the other
/// half; <see cref="FileBinding{T, TFormat, TMedium}"/> joins them.
/// </summary>
/// <remarks>
/// <para>
/// A medium declares what it can do by implementing capability interfaces
/// (<see cref="IWritableMedium"/>, <see cref="IStagingMedium"/>,
/// <see cref="IByteAddressableBinding"/>), so an anchor's opt-ins accept or
/// reject it at compile time. A medium package adds one record and one entry
/// method on <see cref="FileFormat{T, TSelf}"/>; no format changes.
/// </para>
/// <para>
/// Like any description, constructing or re-valuing a medium performs no I/O.
/// Only <see cref="CreateMedium"/> builds the live <see cref="IStorageMedium"/>.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The deriving record.</typeparam>
public abstract record Medium<TSelf> : IAnd<TSelf, TSelf>
  where TSelf : Medium<TSelf>
{
  /// <summary>This medium as its own type (<c>=&gt; this</c>).</summary>
  protected abstract TSelf Self { get; }

  /// <summary>Where the bytes live, for display (a path or a URI).</summary>
  public abstract string Location { get; }

  /// <summary>
  /// The medium's configurable values, keyed by configuration key under
  /// <c>Flowthru:Catalog:&lt;Label&gt;</c>.
  /// </summary>
  public abstract IReadOnlyDictionary<string, string> Values { get; }

  /// <summary>
  /// Every configuration key <see cref="WithValues"/> reads, set or not
  /// (<c>Path</c>; <c>Bucket</c> and <c>Key</c>). A file binding accepts
  /// these and its format's (<see cref="IBinding{T}.AcceptedKeys"/>);
  /// pre-flight fails any other configured key.
  /// </summary>
  public abstract IReadOnlyList<string> AcceptedKeys { get; }

  /// <summary>
  /// A copy with the values found in <paramref name="values"/> applied;
  /// keys outside <see cref="AcceptedKeys"/> are ignored. Returns the
  /// medium's own type: configuration can repoint a medium, never swap it
  /// for another kind.
  /// </summary>
  public abstract TSelf WithValues(IReadOnlyDictionary<string, string> values);

  /// <summary>
  /// Build the live medium for this (resolved) description. The only member
  /// allowed to resolve services. A value the medium can't use (a remote
  /// scheme in a local path) throws here, which pre-flight reports as a
  /// binding failure.
  /// </summary>
  public abstract IStorageMedium CreateMedium(BindingContext context);

  TSelf IAnd<TSelf, TSelf>.Left => Self;

  TSelf IAnd<TSelf, TSelf>.Right => Self;
}

/// <summary>
/// A file on the local filesystem, under a named <see cref="LocalRoot"/>
/// (<c>b.Json().OnLocal(Roots.Data).At("orders.json")</c>) or at an absolute
/// path (<c>b.Json().AtPath("/srv/orders.json")</c>). Configure it as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Root</c> (the root's name) and
/// <c>…:Path</c> (relative to the root, or absolute without one).
/// It persists, can be written, stages writes (a hidden temporary name, then
/// a rename), is byte-addressable, and can delete the file (<c>.Transient()</c>). An item on it can have a staging item
/// (<c>.Staged()</c>): a file of the same name in a hidden <c>.staging</c>
/// directory beside it, on the same root, published by renaming it into place.
/// </summary>
public sealed partial record LocalMedium
  : Medium<LocalMedium>,
    IPersistentMedium,
    IStagingMedium,
    IByteAddressableBinding,
    IStageableBinding,
    IInPlacePublishBinding,
    IDeletableBinding,
    ILocalRooted
{
  /// <summary>The directory beside a file that holds its staging item's file.</summary>
  public const string StagingDirectory = ".staging";

  /// <summary>Configuration key of <see cref="Root"/>: the root's name.</summary>
  public const string RootKey = "Root";

  /// <summary>
  /// A local file at <paramref name="path"/>, which must be absolute: a
  /// relative one fails when the item binds.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="path"/> is blank.</exception>
  public LocalMedium(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    Path = path;
  }

  /// <summary>
  /// A local file at <paramref name="path"/> under <paramref name="root"/>.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="path"/> is blank or absolute.
  /// </exception>
  public LocalMedium(LocalRoot root, string path)
    : this(path)
  {
    ArgumentNullException.ThrowIfNull(root);
    if (LocalRoot.IsAbsolute(path))
      throw new ArgumentException(
        $"'{path}' is absolute; a path under root '{root.Name}' is relative to its directory. "
          + "Bind an absolute path with .AtPath(…) instead.",
        nameof(path)
      );
    Root = root;
  }

  /// <summary>
  /// The root <see cref="Path"/> is under, or <c>null</c> when
  /// <see cref="Path"/> is absolute.
  /// </summary>
  public LocalRoot? Root { get; private init; }

  /// <summary>The file path: relative to <see cref="Root"/>, or absolute without one.</summary>
  public string Path { get; private init; }

  /// <inheritdoc/>
  protected override LocalMedium Self => this;

  /// <inheritdoc/>
  public override string Location => Root is { } root ? $"{Path} (under root {root.Name})" : Path;

  /// <inheritdoc/>
  /// <remarks><c>Root</c> (when the file is under one) and <c>Path</c>.</remarks>
  public override IReadOnlyDictionary<string, string> Values =>
    Root is { } root
      ? new Dictionary<string, string> { [RootKey] = root.Name, [BindingKeys.Path] = Path }
      : new Dictionary<string, string> { [BindingKeys.Path] = Path };

  /// <inheritdoc/>
  /// <remarks>
  /// <c>Root</c> and <c>Path</c>, whether or not the file is under a root:
  /// configuring <c>Root</c> moves an absolute-path item onto that root.
  /// </remarks>
  public override IReadOnlyList<string> AcceptedKeys => [RootKey, BindingKeys.Path];

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">A configured root name isn't a usable name.</exception>
  public override LocalMedium WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var medium = this;
    if (values.TryGetValue(BindingKeys.Path, out var path) && !string.IsNullOrWhiteSpace(path))
      medium = medium with { Path = path };
    if (values.TryGetValue(RootKey, out var name) && !string.IsNullOrWhiteSpace(name))
      medium = medium with { Root = LocalRoot.FromValue(RootKey, name) };
    return medium;
  }

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">
  /// The path starts with a URI scheme (<c>s3://</c>, <c>https://</c>): a
  /// local medium is local-only. Or the root isn't bound, the path is
  /// relative with no root, or absolute under one
  /// (<see cref="BindingContext.ResolvePath"/>).
  /// </exception>
  public override IStorageMedium CreateMedium(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    if (SchemeOf(Path) is { } scheme)
      throw new InvalidOperationException(
        $"AtPath takes a local file path, but '{Path}' starts with {scheme}://. "
          + "Bind a remote location through its medium's method instead of AtPath: "
          + ".OnS3(bucket).At(key) for s3://, .OnHttp(baseUri).At(path) for http(s)://."
      );
    return new FileStorageMedium(context.ResolvePath(Root, Path));
  }

  /// <inheritdoc/>
  public ISupportsByteLocation CreateByteLocation(BindingContext context) =>
    (FileStorageMedium)CreateMedium(context);

  /// <inheritdoc/>
  /// <remarks>
  /// The item's format on a local file of the same name in the
  /// <see cref="StagingDirectory"/> directory beside it
  /// (<see cref="StagingMedium"/>), on the same volume, so publishing is a
  /// rename.
  /// </remarks>
  public IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.OnMedium(StagingMedium());
  }

  /// <summary>
  /// Where a file here stages: the same file name in the
  /// <see cref="StagingDirectory"/> directory beside it, on the same root,
  /// <c>data/orders.csv</c> at <c>data/.staging/orders.csv</c>.
  /// </summary>
  public LocalMedium StagingMedium()
  {
    var directory = System.IO.Path.GetDirectoryName(Path);
    var name = System.IO.Path.GetFileName(Path);
    return this with
    {
      Path = string.IsNullOrEmpty(directory)
        ? System.IO.Path.Combine(StagingDirectory, name)
        : System.IO.Path.Combine(directory, StagingDirectory, name),
    };
  }

  /// <inheritdoc/>
  public ISupportsInPlacePublish CreateInPlacePublish(BindingContext context) =>
    (FileStorageMedium)CreateMedium(context);

  /// <inheritdoc/>
  public ISupportsDelete CreateDelete(BindingContext context) =>
    (FileStorageMedium)CreateMedium(context);

  /// <summary>
  /// The URI scheme <paramref name="path"/> starts with, or <c>null</c> for a
  /// plain path. <c>file://</c> counts as local.
  /// </summary>
  internal static string? SchemeOf(string path)
  {
    var match = SchemePattern().Match(path);
    return
      match.Success
      && !string.Equals(match.Groups[1].Value, "file", StringComparison.OrdinalIgnoreCase)
      ? match.Groups[1].Value
      : null;
  }

  [GeneratedRegex("^([A-Za-z][A-Za-z0-9+.-]+)://")]
  private static partial Regex SchemePattern();
}
