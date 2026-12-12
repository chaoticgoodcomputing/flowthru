using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A resource on a web server, as the location of a file binding:
/// <c>.Bind(b =&gt; b.Csv().OnHttp("https://example.org/data/").At("rates.csv"))</c>.
/// Any file format works on it. Inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <para>
/// The resource persists, so an item that opts into <c>.Persistent()</c> can
/// be bound to it. It is read-only: an item bound to it can be read, and streamed
/// when its format streams, but not written, so it can't opt into
/// <c>.Staged()</c> or <c>.StreamingSink()</c>. Nor can it say where its
/// bytes live for an engine to read natively (<c>.ByteAddressable()</c>).
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: <c>BaseUri</c>
/// and <c>Path</c>, the resource's path under the base URI. The host connects
/// with <c>builder.UseHttp()</c>, which can also cache downloads on disk.
/// </para>
/// </remarks>
public sealed record HttpMedium : Medium<HttpMedium>, IPersistentMedium
{
  /// <summary>Configuration key of <see cref="BaseUri"/>.</summary>
  public const string BaseUriKey = "BaseUri";

  /// <summary>The resource <paramref name="path"/> under <paramref name="baseUri"/>.</summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="baseUri"/> isn't an absolute <c>http</c> or <c>https</c>
  /// URI, or <paramref name="path"/> is blank or a URI of its own.
  /// </exception>
  public HttpMedium(Uri baseUri, string path)
  {
    BaseUri = CheckBase(baseUri, nameof(baseUri));
    Path = CheckPath(path, nameof(path));
  }

  /// <summary>The server address resources are found under (<c>https://example.org/data/</c>).</summary>
  public Uri BaseUri { get; private init; }

  /// <summary>The resource's path under <see cref="BaseUri"/> (<c>rates.csv</c>).</summary>
  public string Path { get; private init; }

  /// <summary>
  /// The resource's address: <see cref="Path"/> under <see cref="BaseUri"/>,
  /// whether or not the base ends with a slash.
  /// </summary>
  public Uri Uri =>
    new(
      BaseUri.AbsoluteUri.EndsWith('/') ? BaseUri : new Uri(BaseUri.AbsoluteUri + "/"),
      Path.TrimStart('/')
    );

  /// <inheritdoc/>
  protected override HttpMedium Self => this;

  /// <inheritdoc/>
  public override string Location => Uri.AbsoluteUri;

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string>
    {
      [BaseUriKey] = BaseUri.AbsoluteUri,
      [BindingKeys.Path] = Path,
    };

  /// <inheritdoc/>
  public override IReadOnlyList<string> AcceptedKeys => [BaseUriKey, BindingKeys.Path];

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">
  /// A configured base URI isn't an absolute <c>http</c> or <c>https</c> URI,
  /// or a configured path is blank.
  /// </exception>
  public override HttpMedium WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var self = this;
    if (values.TryGetValue(BaseUriKey, out var baseUri))
    {
      self = self with
      {
        BaseUri =
          Uri.TryCreate(baseUri.Trim(), UriKind.Absolute, out var parsed) && IsHttp(parsed)
            ? parsed
            : throw BindingValues.Malformed(BaseUriKey, baseUri, "an absolute http(s) URI"),
      };
    }
    if (values.TryGetValue(BindingKeys.Path, out var path))
    {
      self = self with
      {
        Path = IsPath(path)
          ? path
          : throw BindingValues.Malformed(BindingKeys.Path, path, "a path under the base URI"),
      };
    }
    return self;
  }

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">The host didn't call <c>UseHttp()</c>.</exception>
  public override IStorageMedium CreateMedium(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return context
      .RequireService<IStorageMediumFactory<HttpMedium>>("Register it with builder.UseHttp().")
      .Create(this);
  }

  private static bool IsHttp(Uri uri) =>
    uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

  private static bool IsPath(string path) =>
    !string.IsNullOrWhiteSpace(path) && !path.Contains("://", StringComparison.Ordinal);

  private static Uri CheckBase(Uri baseUri, string name)
  {
    ArgumentNullException.ThrowIfNull(baseUri, name);
    return baseUri.IsAbsoluteUri && IsHttp(baseUri)
      ? baseUri
      : throw new ArgumentException(
        $"The base URI must be an absolute http or https URI; got '{baseUri}'.",
        name
      );
  }

  private static string CheckPath(string path, string name) =>
    IsPath(path)
      ? path
      : throw new ArgumentException(
        $"The path must be a non-blank path under the base URI; got '{path}'.",
        name
      );
}

/// <summary>
/// The web-server location entry point on every file format:
/// <c>b.Csv().OnHttp("https://example.org/data/").At("rates.csv")</c>.
/// </summary>
public static class HttpMediumExtensions
{
  /// <summary>
  /// Read the value from a web server under <paramref name="baseUri"/>; name
  /// the resource with <see cref="HttpLocation{T, TFormat}.At"/>.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="baseUri"/> isn't an absolute <c>http</c> or <c>https</c> URI.
  /// </exception>
  public static HttpLocation<T, TFormat> OnHttp<T, TFormat>(
    this FileFormat<T, TFormat> format,
    Uri baseUri
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
  {
    ArgumentNullException.ThrowIfNull(format);
    // Validate now, so a bad base fails where it's written.
    _ = new HttpMedium(baseUri, "_");
    return new(format, baseUri);
  }

  /// <inheritdoc cref="OnHttp{T, TFormat}(FileFormat{T, TFormat}, Uri)"/>
  public static HttpLocation<T, TFormat> OnHttp<T, TFormat>(
    this FileFormat<T, TFormat> format,
    string baseUri
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(baseUri);
    return Uri.TryCreate(baseUri, UriKind.Absolute, out var parsed)
      ? format.OnHttp(parsed)
      : throw new ArgumentException(
        $"The base URI must be an absolute http or https URI; got '{baseUri}'.",
        nameof(baseUri)
      );
  }
}

/// <summary>
/// A file format and a web server, waiting for the resource's path:
/// <c>.OnHttp("https://example.org/data/").At("rates.csv")</c>.
/// </summary>
/// <typeparam name="T">The value the resource holds.</typeparam>
/// <typeparam name="TFormat">The file format.</typeparam>
public sealed class HttpLocation<T, TFormat>
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
{
  private readonly FileFormat<T, TFormat> _format;
  private readonly Uri _baseUri;

  internal HttpLocation(FileFormat<T, TFormat> format, Uri baseUri)
  {
    _format = format;
    _baseUri = baseUri;
  }

  /// <summary>Read the resource at <paramref name="path"/> under the base URI.</summary>
  /// <exception cref="ArgumentException"><paramref name="path"/> is blank or a URI of its own.</exception>
  public FileBinding<T, TFormat, HttpMedium> At(string path) =>
    _format.On(new HttpMedium(_baseUri, path));
}
