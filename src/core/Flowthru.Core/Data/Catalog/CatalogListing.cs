using System.Text.RegularExpressions;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// One registered catalog as <c>flowthru catalog list</c> shows it: its label,
/// the environment it selected, and every item it declares
/// (<see cref="CatalogInspector.List"/>).
/// </summary>
/// <param name="Label">The catalog's label (<see cref="CatalogAbstract.CatalogLabel"/>).</param>
/// <param name="Environment">The selected environment's case name; <c>null</c> for a single-environment catalog.</param>
/// <param name="Items">Every item the catalog declares, in declaration order.</param>
/// <param name="Problem">Why the catalog couldn't be resolved from the host's services; <c>null</c> when it was.</param>
public sealed record CatalogListing(
  string Label,
  string? Environment,
  IReadOnlyList<ItemListing> Items,
  string? Problem = null
);

/// <summary>
/// One catalog item as <c>flowthru catalog list</c> shows it: what it holds,
/// where the selected environment binds it, and what its declaration says.
/// </summary>
/// <param name="Label">The item's label.</param>
/// <param name="TypeName">The type the item holds, as C# writes it (<c>IEnumerable&lt;Company&gt;</c>).</param>
/// <param name="Binding">The effective binding; <c>null</c> when the item couldn't be bound, or wasn't declared through <c>Declare(…)</c>.</param>
/// <param name="Problem">Why the item couldn't be declared, such as a binding that doesn't resolve; <c>null</c> when it was.</param>
/// <param name="Constraints">The constraints its declaration gives (<c>.ReadOnly()</c>, <c>.MaxWriters(n)</c>, …).</param>
/// <param name="Capabilities">The capabilities it opted into (<see cref="ItemCapability"/>), in opt-in order.</param>
/// <param name="Transient"><c>true</c> when it's declared <c>.Transient()</c>: Core deletes it after a run that succeeds.</param>
/// <param name="Staging">Its staging item (<c>.Staged()</c>); <c>null</c> when it has none.</param>
/// <param name="Metadata">Its description, custom doc elements and schema fields (<see cref="ItemExtensions.Metadata"/>).</param>
/// <param name="HoldsState">
/// The Flowthru state the host keeps in it, <c>"cache manifest"</c> or
/// <c>"recorded metadata"</c>; <c>null</c> for an item of the flows' data.
/// </param>
public sealed record ItemListing(
  string Label,
  string TypeName,
  BindingListing? Binding,
  string? Problem,
  ItemConstraints Constraints,
  IReadOnlyList<string> Capabilities,
  bool Transient,
  ItemListing? Staging,
  ItemMetadata Metadata,
  string? HoldsState = null
);

/// <summary>
/// An item's effective binding in the selected environment: its format and
/// medium, each value after configuration overrides, and the root a local
/// binding is under, with secrets redacted (<see cref="BindingValueListing.Redacted"/>).
/// </summary>
/// <param name="Format">The format or store (<c>csv</c>, <c>efcore</c>, <c>memory</c>; <see cref="IBinding{T}.Format"/>).</param>
/// <param name="Medium">
/// Where a file binding's bytes live (<c>local</c>, <c>s3</c>, <c>http</c>);
/// <c>null</c> for a store, which is its own medium.
/// </param>
/// <param name="Implicit"><c>true</c> when the item declares no <c>.Bind</c> and is kept in memory.</param>
/// <param name="Services">The host services the binding uses, as C# writes their types.</param>
/// <param name="Values">The binding's values, by key.</param>
/// <param name="AcceptedKeys">
/// The configuration keys the binding reads (<see cref="IBinding{T}.AcceptedKeys"/>),
/// set or not.
/// </param>
/// <param name="IgnoredConfigurationKeys">
/// Keys configuration sets under <c>Flowthru:Catalog:&lt;Label&gt;</c> that
/// aren't among <paramref name="AcceptedKeys"/>, as full configuration keys,
/// a list once (<c>…:NullValues</c>). They reach nothing, so pre-flight
/// fails them (FT3017).
/// </param>
public sealed record BindingListing(
  string Format,
  string? Medium,
  bool Implicit,
  IReadOnlyList<string> Services,
  IReadOnlyList<BindingValueListing> Values,
  IReadOnlyList<string> AcceptedKeys,
  IReadOnlyList<string> IgnoredConfigurationKeys
)
{
  /// <summary>
  /// The root a local binding is under, with the directory it resolved to;
  /// <c>null</c> for a binding on no root.
  /// </summary>
  public RootListing? Root { get; init; }

  /// <summary>
  /// The listing of <paramref name="binding"/>, the resolved description of
  /// the item <paramref name="label"/>, given the keys configuration sets for
  /// it (<see cref="BindingContext.ConfiguredKeys"/>) and the
  /// <paramref name="context"/> its root resolves in.
  /// </summary>
  internal static BindingListing Of<T>(
    string label,
    IBinding<T> binding,
    bool bindsImplicitly,
    BindingContext context
  )
    where T : notnull
  {
    var configuredKeys = context.ConfiguredKeys(label);
    var configured = configuredKeys
      .GroupBy(ListBase, StringComparer.OrdinalIgnoreCase)
      .ToDictionary(g => g.Key, g => g.Key, StringComparer.OrdinalIgnoreCase);
    var values = binding
      .Values.OrderBy(v => v.Key, StringComparer.Ordinal)
      .Select(v =>
      {
        var redacted = SecretRedaction.Redact(v.Key, v.Value);
        return new BindingValueListing(
          v.Key,
          redacted ?? v.Value,
          configured.TryGetValue(ListBase(v.Key), out var key)
            ? ConfigurationKey(label, key)
            : null,
          redacted is not null
        );
      })
      .ToList();
    var accepted = binding.AcceptedKeys;
    var ignored = configured
      .Keys.Where(k => !accepted.Contains(k, StringComparer.OrdinalIgnoreCase))
      .Select(k => ConfigurationKey(label, k))
      .ToList();
    return new BindingListing(
      binding.Format,
      MediumOf(binding),
      bindsImplicitly,
      binding
        .ServiceDependencies.Select(d =>
          d is ServiceDependency.CSharp service
            ? BindingContext.NameOf(service.ServiceType)
            : d.DisplayName
        )
        .ToList(),
      values,
      accepted,
      ignored
    )
    {
      Root = RootOf(binding) is { } root ? RootListing.Of(root, context) : null,
    };
  }

  /// <summary>How the binding reads: <c>csv on s3</c>, <c>efcore-query</c>.</summary>
  internal string Shape => Medium is { } medium ? $"{Format} on {medium}" : Format;

  // A local file's medium half, or a local directory binding (its own medium).
  internal static LocalRoot? RootOf<T>(IBinding<T> binding)
    where T : notnull =>
    binding is IBinding<T, object, object> { MediumPart: ILocalRooted { Root: { } root } }
      ? root
      : null;

  internal static string ConfigurationKey(string label, string key) =>
    $"{BindingContext.CatalogSection}:{label}:{key}";

  // A list's entries (NullValues:0, NullValues:1) are one value to configure.
  internal static string ListBase(string key) =>
    Regex.Replace(key, @":\d+$", "", RegexOptions.None, TimeSpan.FromSeconds(1));

  // A file binding's medium half; a store is its own medium.
  private static string? MediumOf<T>(IBinding<T> binding)
    where T : notnull =>
    binding is IBinding<T, object, object> { MediumPart: var medium }
    && !ReferenceEquals(medium, binding)
    && medium is not null
      ? MediumName(medium.GetType())
      : null;

  // LocalMedium → local, S3Medium → s3, EFCoreDocumentMedium<TContext> → efcore-document.
  private static string MediumName(Type type)
  {
    var name = type.Name;
    if (name.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0)
      name = name[..tick];
    if (name.EndsWith("Medium", StringComparison.Ordinal) && name.Length > "Medium".Length)
      name = name[..^"Medium".Length];
    return Regex
      .Replace(name, "(?<=[a-z0-9])(?=[A-Z])", "-", RegexOptions.None, TimeSpan.FromSeconds(1))
      .ToLowerInvariant();
  }
}

/// <summary>The root a local binding is under, and where it is in this host.</summary>
/// <param name="Name">The root's name (<c>Data</c>).</param>
/// <param name="Directory">The directory it resolved to.</param>
/// <param name="ConfigurationKey">
/// The configuration key that set the directory (<c>Flowthru:Roots:Data</c>);
/// <c>null</c> when the host bound it in code (<c>BindRoot</c>).
/// </param>
public sealed record RootListing(string Name, string Directory, string? ConfigurationKey)
{
  internal static RootListing Of(LocalRoot root, BindingContext context)
  {
    var (directory, key) = context.ResolveRoot(root);
    return new RootListing(root.Name, directory, key);
  }
}

/// <summary>One value of an item's effective binding.</summary>
/// <param name="Key">The value's key (<c>Path</c>, <c>Bucket</c>, <c>NullValues:0</c>).</param>
/// <param name="Value">The resolved value, or <c>[redacted]</c> when it's a secret.</param>
/// <param name="ConfigurationKey">
/// The configuration key that set it (<c>Flowthru:Catalog:Companies:Path</c>);
/// <c>null</c> when it's the value written in code.
/// </param>
/// <param name="Redacted"><c>true</c> when <paramref name="Value"/> was withheld, or partly withheld, as a secret.</param>
public sealed record BindingValueListing(
  string Key,
  string Value,
  string? ConfigurationKey,
  bool Redacted
);

/// <summary>
/// Which binding values are secrets, and what is shown in their place. A
/// listing never carries a secret, so no consumer of it can print one.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>A value whose key names a secret (<c>Password</c>, <c>ApiKey</c>,
///     <c>SecretAccessKey</c>, <c>SessionToken</c>, <c>ConnectionString</c>, …)
///     is withheld whole.</item>
///   <item>A value shaped like a connection string (<c>Server=…;Password=…</c>)
///     is withheld whole, whatever its key.</item>
///   <item>A URI keeps its scheme, host and path; its user information
///     (<c>user:password@</c>) and its query (a presigned or SAS URL's
///     signature) are withheld.</item>
/// </list>
/// A bare <c>Key</c> is not a secret: it's an S3 object key or a document key.
/// </remarks>
internal static class SecretRedaction
{
  /// <summary>What a withheld value or part of one shows instead.</summary>
  public const string Withheld = "[redacted]";

  private static readonly string[] SecretKeyParts =
  [
    "password",
    "passwd",
    "pwd",
    "secret",
    "token",
    "credential",
    "apikey",
    "api_key",
    "api-key",
    "accesskey",
    "access_key",
    "accountkey",
    "privatekey",
    "private_key",
    "connectionstring",
    "connection_string",
    "signature",
    "authorization",
  ];

  // Keywords that start a connection string (ADO.NET, Npgsql, SQLite, Azure).
  private static readonly Regex ConnectionString =
    new(
      @"^\s*(server|host|data\s*source|datasource|database|initial\s*catalog|user\s*id|uid|"
        + @"username|password|pwd|endpoint|accountname|accountkey|defaultendpointsprotocol|"
        + @"sharedaccesskey(name)?|sharedaccesssignature|filename|port)\s*=",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
      TimeSpan.FromSeconds(1)
    );

  /// <summary>
  /// What to show for the value <paramref name="value"/> under
  /// <paramref name="key"/>; <c>null</c> when it holds no secret and is
  /// shown as it is.
  /// </summary>
  public static string? Redact(string key, string value)
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(value);
    if (IsSecretKey(key))
      return Withheld;
    if (ConnectionString.IsMatch(value) || LooksLikeKeyValuePairs(value))
      return Withheld;
    return RedactUri(value);
  }

  /// <summary><c>true</c> when <paramref name="key"/> names a secret.</summary>
  public static bool IsSecretKey(string key)
  {
    var lower = key.ToLowerInvariant();
    return SecretKeyParts.Any(part => lower.Contains(part, StringComparison.Ordinal));
  }

  // Two or more `name=value` pairs separated by `;`: a connection string of
  // a provider the keyword list doesn't know.
  private static bool LooksLikeKeyValuePairs(string value) =>
    value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      is { Length: >= 2 } pairs
    && pairs.All(p => p.IndexOf('=', StringComparison.Ordinal) > 0);

  // scheme://user:password@host/path?query#fragment → scheme://[redacted]@host/path?[redacted]#fragment
  private static string? RedactUri(string value)
  {
    var scheme = value.IndexOf("://", StringComparison.Ordinal);
    if (scheme <= 0)
      return null;
    var authorityStart = scheme + 3;
    var authorityEnd = value.IndexOfAny(['/', '?', '#'], authorityStart);
    if (authorityEnd < 0)
      authorityEnd = value.Length;
    var redacted = false;
    var at = value.LastIndexOf('@', authorityEnd - 1, authorityEnd - authorityStart);
    if (at >= authorityStart)
    {
      value = value[..authorityStart] + Withheld + value[at..];
      redacted = true;
    }
    var query = value.IndexOf('?', StringComparison.Ordinal);
    if (query >= 0)
    {
      var fragment = value.IndexOf('#', query);
      var rest = fragment >= 0 ? value[fragment..] : "";
      if (query + 1 < (fragment >= 0 ? fragment : value.Length))
      {
        value = value[..(query + 1)] + Withheld + rest;
        redacted = true;
      }
    }
    return redacted ? value : null;
  }
}
