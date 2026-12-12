using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// An object in an S3 bucket (or any S3-compatible store), as the location of
/// a file binding: <c>.Bind(b =&gt; b.Csv().OnS3("lake").At("orders.csv"))</c>.
/// Any file format works on it. Inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <para>
/// An object persists, can be written, and can say where its bytes live
/// (<c>.ByteAddressable()</c>), so an engine such as DuckDB reads and writes
/// it natively. An item on it can have a staging item (<c>.Staged()</c>): an
/// object of the same name under <c>.staging/</c> beside it, in the same
/// bucket, published by a server-side copy that then deletes the staging
/// object. A <c>PUT</c> already replaces an object at once, so a write has
/// no hidden stage of its own.
/// </para>
/// <para>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: <c>Bucket</c>
/// and <c>Key</c>. The host connects to S3 with <c>builder.UseS3()</c>.
/// </para>
/// </remarks>
public sealed record S3Medium
  : Medium<S3Medium>,
    IWritableMedium,
    IPersistentMedium,
    IByteAddressableBinding,
    IStageableBinding,
    IInPlacePublishBinding
{
  /// <summary>The key prefix beside an object that holds its staging item's object.</summary>
  public const string StagingPrefix = ".staging";

  /// <summary>Configuration key of <see cref="Bucket"/>.</summary>
  public const string BucketKey = "Bucket";

  /// <summary>Configuration key of <see cref="Key"/>.</summary>
  public const string KeyKey = "Key";

  /// <summary>The object <paramref name="key"/> in <paramref name="bucket"/>.</summary>
  /// <exception cref="ArgumentException">The bucket or the key is blank.</exception>
  public S3Medium(string bucket, string key)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
    ArgumentException.ThrowIfNullOrWhiteSpace(key);
    Bucket = bucket;
    Key = key;
  }

  /// <summary>The bucket.</summary>
  public string Bucket { get; private init; }

  /// <summary>The object's key within <see cref="Bucket"/> (<c>raw/orders.csv</c>).</summary>
  public string Key { get; private init; }

  /// <inheritdoc/>
  protected override S3Medium Self => this;

  /// <inheritdoc/>
  public override string Location => $"s3://{Bucket}/{Key}";

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values =>
    new Dictionary<string, string> { [BucketKey] = Bucket, [KeyKey] = Key };

  /// <inheritdoc/>
  public override IReadOnlyList<string> AcceptedKeys => [BucketKey, KeyKey];

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">A configured bucket or key is blank.</exception>
  public override S3Medium WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    return this with
    {
      Bucket = NonBlank(values, BucketKey) ?? Bucket,
      Key = NonBlank(values, KeyKey) ?? Key,
    };
  }

  /// <inheritdoc/>
  /// <exception cref="InvalidOperationException">The host didn't call <c>UseS3()</c>.</exception>
  public override IStorageMedium CreateMedium(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return context
      .RequireService<IStorageMediumFactory<S3Medium>>(
        "Register it with builder.UseS3(), or builder.UseLocalS3(…) to work offline."
      )
      .Create(this);
  }

  /// <inheritdoc/>
  public ISupportsByteLocation CreateByteLocation(BindingContext context) =>
    (ISupportsByteLocation)CreateMedium(context);

  /// <inheritdoc/>
  /// <remarks>
  /// The item's format on the object of the same name under
  /// <see cref="StagingPrefix"/> beside it (<see cref="StagingMedium"/>), so
  /// publishing is a server-side copy. Configure another place under the
  /// staging item's label (<c>Flowthru:Catalog:Orders.Staging:Key</c>).
  /// </remarks>
  public IBinding<T> DeriveStaging<T>(StagingRequest<T> item)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.OnMedium(StagingMedium());
  }

  /// <summary>
  /// Where an object here stages: the same name under
  /// <see cref="StagingPrefix"/> beside it, in the same bucket,
  /// <c>raw/orders.csv</c> at <c>raw/.staging/orders.csv</c>.
  /// </summary>
  public S3Medium StagingMedium()
  {
    var slash = Key.LastIndexOf('/');
    return this with
    {
      Key =
        slash < 0
          ? $"{StagingPrefix}/{Key}"
          : $"{Key[..slash]}/{StagingPrefix}/{Key[(slash + 1)..]}",
    };
  }

  /// <inheritdoc/>
  public ISupportsInPlacePublish CreateInPlacePublish(BindingContext context) =>
    (ISupportsInPlacePublish)CreateMedium(context);

  private static string? NonBlank(IReadOnlyDictionary<string, string> values, string key)
  {
    if (!values.TryGetValue(key, out var value))
      return null;
    return string.IsNullOrWhiteSpace(value)
      ? throw BindingValues.Malformed(key, value, "a non-blank value")
      : value;
  }
}

/// <summary>
/// The S3 location entry point on every file format:
/// <c>b.Parquet().OnS3("lake").At("raw/orders.parquet")</c>.
/// </summary>
public static class S3MediumExtensions
{
  /// <summary>
  /// Store the value in an object in <paramref name="bucket"/>; name the
  /// object with <see cref="S3Location{T, TFormat}.At"/>.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="bucket"/> is blank.</exception>
  public static S3Location<T, TFormat> OnS3<T, TFormat>(
    this FileFormat<T, TFormat> format,
    string bucket
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
  {
    ArgumentNullException.ThrowIfNull(format);
    ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
    return new(format, bucket);
  }
}

/// <summary>
/// A file format and an S3 bucket, waiting for the object's key:
/// <c>.OnS3("lake").At("raw/orders.parquet")</c>.
/// </summary>
/// <typeparam name="T">The value the object holds.</typeparam>
/// <typeparam name="TFormat">The file format.</typeparam>
public sealed class S3Location<T, TFormat>
  where T : notnull
  where TFormat : FileFormat<T, TFormat>
{
  private readonly FileFormat<T, TFormat> _format;
  private readonly string _bucket;

  internal S3Location(FileFormat<T, TFormat> format, string bucket)
  {
    _format = format;
    _bucket = bucket;
  }

  /// <summary>Store the value in the object at <paramref name="key"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="key"/> is blank.</exception>
  public FileBinding<T, TFormat, S3Medium> At(string key) => _format.On(new S3Medium(_bucket, key));
}
