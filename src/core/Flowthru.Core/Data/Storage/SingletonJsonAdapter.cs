using System.Text.Json;
using System.Text.Json.Serialization;
using Flowthru.Data.Schema;
using Flowthru.Data.Schema.Mapping;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Storage;

/// <summary>
/// Storage adapter for a single <typeparamref name="T"/> value persisted
/// as a JSON object (not wrapped in an array). Used for items like
/// trained models, computed metrics, or configuration documents — single
/// values that don't fit the row-oriented enumerable shape.
/// </summary>
/// <typeparam name="T">The schema type stored as a single value.</typeparam>
/// <remarks>
/// <para>
/// Two backing shapes are supported. The bare-path constructors wire
/// directly into <see cref="FileStorageMedium"/> and use the
/// optimised file-stream paths for I/O and inspection. The
/// <see cref="IStorageMedium"/> constructors compose over any medium —
/// HTTP, S3, etc. — and route I/O through the medium's stream
/// primitives, so <c>b.Json().OnHttp(baseUri).At(path)</c> works
/// end-to-end.
/// </para>
/// </remarks>
public sealed class SingletonJsonAdapter<T>
  : IStorageAdapter<T>,
    IHasStorageMedium,
    ISupportsFingerprint,
    ISupportsStagedWrite<T>,
    ISupportsStagedLeftoverCleanup,
    ISupportsDelete
  where T : notnull, IStructuredSerializable
{
  private readonly IStorageMedium _medium;
  private readonly string? _filePath;
  private readonly JsonSerializerOptions _options;

  /// <summary>
  /// Construct an adapter directly over a filesystem path. Equivalent
  /// to wrapping the path in a <see cref="FileStorageMedium"/>; the
  /// dedicated overload preserves the historical fast-path for callers
  /// that already know the location is local.
  /// </summary>
  public SingletonJsonAdapter(string filePath)
    : this(filePath, DefaultOptions()) { }

  /// <summary>
  /// Construct an adapter directly over a filesystem path with explicit
  /// JSON serialization options.
  /// </summary>
  public SingletonJsonAdapter(string filePath, JsonSerializerOptions options)
  {
    if (string.IsNullOrWhiteSpace(filePath))
    {
      throw new ArgumentException("File path cannot be null or whitespace", nameof(filePath));
    }
    _filePath = filePath;
    _medium = new FileStorageMedium(filePath);
    _options = ConfigureConverters(options);
  }

  /// <summary>An adapter over <paramref name="medium"/> sharing already-configured <paramref name="configured"/>.</summary>
  private SingletonJsonAdapter(IStorageMedium medium, JsonSerializerOptions configured, bool _)
  {
    _medium = medium;
    _filePath = medium is FileStorageMedium fileMedium ? fileMedium.FilePath : null;
    _options = configured;
  }

  /// <summary>
  /// Construct an adapter over an arbitrary <see cref="IStorageMedium"/>
  /// — typically a remote one a typed medium built. The medium's
  /// <see cref="IStorageMedium.ReadStream"/> /
  /// <see cref="IStorageMedium.WriteStream"/> primitives are used for
  /// I/O and inspection.
  /// </summary>
  public SingletonJsonAdapter(IStorageMedium medium)
    : this(medium, DefaultOptions()) { }

  /// <summary>
  /// Construct an adapter over an arbitrary <see cref="IStorageMedium"/>
  /// with explicit JSON serialization options.
  /// </summary>
  public SingletonJsonAdapter(IStorageMedium medium, JsonSerializerOptions options)
  {
    _medium = medium ?? throw new ArgumentNullException(nameof(medium));
    // Capture file path for fast-path file-only operations only if this
    // is in fact a FileStorageMedium — otherwise leave null and route
    // everything through the medium's stream primitives.
    _filePath = medium is FileStorageMedium fileMedium ? fileMedium.FilePath : null;
    _options = ConfigureConverters(options);
  }

  /// <summary>
  /// The serializer options this adapter reads and writes with by default, for
  /// code that must produce the same JSON outside the adapter.
  /// </summary>
  internal static JsonSerializerOptions SerializerOptions() =>
    ConfigureConverters(DefaultOptions());

  private static JsonSerializerOptions DefaultOptions() =>
    new()
    {
      WriteIndented = true,
      PropertyNamingPolicy = null,
      DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

  private static JsonSerializerOptions ConfigureConverters(JsonSerializerOptions options)
  {
    if (options is null)
      throw new ArgumentNullException(nameof(options));
    options.Converters.Add(new SerializedLabelJsonConverterFactory());
    // [SerializedEnum]-decorated enum properties honor their declared
    // mapping (parallel to JsonFormatSerializer). Without this, enums
    // round-trip as ordinals/member names and the on-disk wire format
    // diverges from every other Flowthru format adapter.
    options.Converters.Add(new SerializedEnumJsonConverterFactory());
    // A default ImmutableArray<T> is null on disk, as in the Arrow marshaller.
    options.Converters.Add(new ImmutableArrayJsonConverterFactory());
    return options;
  }

  /// <inheritdoc/>
  public StorageTraits Traits => _medium.Traits;

  /// <summary>The medium the document is read from and written to.</summary>
  IStorageMedium IHasStorageMedium.Medium => _medium;

  /// <inheritdoc/>
  public FlowIO<T> Load()
  {
    // Fast path: when backed by a filesystem path, open the file
    // directly for streaming deserialization. Avoids buffering the
    // entire document in memory and preserves the historical
    // FileStream-based behaviour byte-for-byte.
    if (_filePath is not null)
    {
      var filePath = _filePath;
      return FlowIO.LiftAsync(async ct =>
      {
        await using var stream = new FileStream(
          filePath,
          FileMode.Open,
          FileAccess.Read,
          FileShare.Read,
          bufferSize: 4096,
          useAsync: true
        );
        var value = await JsonSerializer
          .DeserializeAsync<T>(stream, _options, ct)
          .ConfigureAwait(false);
        if (value is null)
        {
          throw new InvalidOperationException(
            $"Deserialized null value from singleton JSON file at '{filePath}'."
          );
        }
        return value;
      });
    }

    // Generic path: read through the medium's stream primitives.
    return from stream in _medium.ReadStream()
      from value in FlowIO.LiftAsync(
        async ct =>
        {
          try
          {
            var loaded = await JsonSerializer
              .DeserializeAsync<T>(stream, _options, ct)
              .ConfigureAwait(false);
            if (loaded is null)
            {
              throw new InvalidOperationException(
                "Deserialized null value from singleton JSON medium."
              );
            }
            return loaded;
          }
          finally
          {
            stream.Dispose();
          }
        },
        source: $"SingletonJsonAdapter.Load[{typeof(T).Name}]"
      )
      select value;
  }

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(T data)
  {
    // Fast path: when backed by a filesystem path, write to a temp
    // file and atomically rename — same behaviour the original
    // file-only adapter exposed.
    if (_filePath is not null)
    {
      var filePath = _filePath;
      return FlowIO.LiftAsync(async ct =>
      {
        await AtomicFileWrite
          .WriteAsync(
            filePath,
            (file, token) => JsonSerializer.SerializeAsync(file, data, _options, token),
            ct
          )
          .ConfigureAwait(false);
        return FlowUnit.Default;
      });
    }

    // Generic path: serialize into a MemoryStream, then hand it off
    // to the medium's WriteStream. The medium decides atomicity and
    // transport semantics.
    return from buffer in FlowIO.LiftAsync<Stream>(async ct =>
      {
        var stream = new MemoryStream();
        await JsonSerializer.SerializeAsync(stream, data, _options, ct).ConfigureAwait(false);
        stream.Position = 0;
        return stream;
      })
      from result in _medium.WriteStream(buffer)
      select result;
  }

  /// <inheritdoc/>
  /// <remarks><c>true</c> when the medium stages (a local file's hidden sibling).</remarks>
  public bool CanStage => _medium is ISupportsStagedMedium;

  /// <inheritdoc/>
  /// <remarks>
  /// Writes the document to the medium's staging location; publishing
  /// renames it over the document, discarding deletes it.
  /// </remarks>
  public FlowIO<IStagedWrite<T>> Stage(T data)
  {
    if (_medium is not ISupportsStagedMedium stager)
    {
      return FlowIO.Fail<IStagedWrite<T>>(
        new RuntimeError.External(
          $"SingletonJsonAdapter.Stage[{typeof(T).Name}]",
          new InvalidOperationException(
            $"Storage medium '{_medium.GetType().Name}' can't stage writes "
              + "(it does not implement ISupportsStagedMedium); check CanStage first."
          )
        )
      );
    }
    return stager
      .Stage()
      .Bind(staged =>
      {
        var stagedAdapter = new SingletonJsonAdapter<T>(staged.Medium, _options, true);
        return stagedAdapter
          .Save(data)
          .Map(_ => (IStagedWrite<T>)new StagedDocument(stagedAdapter, staged))
          .Catch(failed => Flow.CleanupDeadline.DiscardThenFail<IStagedWrite<T>>(staged, failed));
      });
  }

  private sealed class StagedDocument(SingletonJsonAdapter<T> staged, IStagedMedium medium)
    : IStagedWrite<T>
  {
    public FlowIO<T> Load() => staged.Load();

    public FlowIO<FlowUnit> Publish() => medium.Publish();

    public FlowIO<FlowUnit> Discard() => medium.Discard();
  }

  /// <inheritdoc/>
  /// <remarks>Forwards to the medium; a no-op when its staging can't be left behind.</remarks>
  public FlowIO<FlowUnit> RemoveStagedLeftovers(DateTimeOffset writtenBefore) =>
    _medium is ISupportsStagedLeftoverCleanup cleanup
      ? cleanup.RemoveStagedLeftovers(writtenBefore)
      : FlowIO.Pure(FlowUnit.Default);

  /// <inheritdoc/>
  public bool CanDelete => _medium is ISupportsDelete { CanDelete: true };

  /// <inheritdoc/>
  /// <remarks>Forwards to the medium; fails when the medium can't delete.</remarks>
  public FlowIO<FlowUnit> Delete() =>
    _medium is ISupportsDelete deletable
      ? deletable.Delete()
      : FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"SingletonJsonAdapter.Delete[{typeof(T).Name}]",
          new InvalidOperationException(
            $"Storage medium '{_medium.GetType().Name}' can't delete what it stores."
          )
        )
      );

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _medium.Exists();

  /// <summary>
  /// Cached set of required field names from the planner — built once
  /// per adapter instance so repeated inspections don't re-reflect.
  /// Case-insensitive comparison matches the planner's
  /// <see cref="PropertyMappingPlan{TRow}.ByFieldName"/> lookup policy
  /// — if <c>Load</c> would find a field, <c>ProbeSample</c> reports
  /// it present.
  /// </summary>
  private static readonly IReadOnlySet<string> _requiredFieldNames = PropertyMappingPlanner
    .Build<T>()
    .RequiredFieldNames.ToHashSet(StringComparer.OrdinalIgnoreCase);

  /// <inheritdoc/>
  /// <remarks>
  /// Verifies that the on-disk JSON object's top-level properties
  /// include every field the schema declares as required (non-nullable).
  /// Extra fields are tolerated — they're silently ignored on Load —
  /// so the rule is <em>data ⊇ schema</em>. Outcomes:
  /// <list type="bullet">
  ///   <item>Source missing → <c>NotFound</c>.</item>
  ///   <item>Source unreadable / malformed JSON → <c>DeserializationError</c>.</item>
  ///   <item>Top-level is not an object → <c>SchemaMismatch</c>.</item>
  ///   <item>Required fields absent → <c>SchemaMismatch</c> with the missing-field diff.</item>
  ///   <item>All required fields present → <c>Success</c> (values are NOT
  ///     value-validated; that's <c>ProbeAllRows</c>'s contract).</item>
  /// </list>
  /// </remarks>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.LiftAsync<ValidationResult>(async ct =>
    {
      var label = typeof(T).Name;

      // Fast-path File.Exists check when local.
      if (_filePath is not null && !File.Exists(_filePath))
      {
        return ValidationResult.Failure(
          catalogKey: label,
          errorType: ValidationErrorType.NotFound,
          message: $"Singleton JSON file not found at '{_filePath}'"
        );
      }

      // For non-file mediums, use the medium's existence probe.
      if (_filePath is null)
      {
        var existsResult = await _medium.Exists().Run(ct).ConfigureAwait(false);
        if (existsResult is EffResult<bool>.Failure existsFailure)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.NotFound,
            message: $"Failed to probe existence for singleton JSON '{label}'",
            details: existsFailure.Error.Message
          );
        }
        if (!((EffResult<bool>.Success)existsResult).Value)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.NotFound,
            message: $"Singleton JSON medium reports no data for '{label}'"
          );
        }
      }

      // Read the document. File-backed paths use a FileStream directly
      // (preserves the original fast-path); other mediums go through
      // ReadStream().
      Stream? stream = null;
      JsonDocument? document = null;
      try
      {
        if (_filePath is not null)
        {
          stream = new FileStream(
            _filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true
          );
        }
        else
        {
          var streamResult = await _medium.ReadStream().Run(ct).ConfigureAwait(false);
          if (streamResult is EffResult<Stream>.Failure streamFailure)
          {
            return ValidationResult.Failure(
              catalogKey: label,
              errorType: ValidationErrorType.NotFound,
              message: $"Failed to open singleton JSON medium for '{label}'",
              details: streamFailure.Error.Message
            );
          }
          stream = ((EffResult<Stream>.Success)streamResult).Value;
        }

        document = await JsonDocument
          .ParseAsync(stream, cancellationToken: ct)
          .ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        return ValidationResult.Failure(
          catalogKey: label,
          errorType: ValidationErrorType.DeserializationError,
          message: $"Failed to parse singleton JSON for '{label}'",
          details: ex.Message
        );
      }
      finally
      {
        stream?.Dispose();
      }

      using (document)
      {
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.SchemaMismatch,
            message: $"Singleton JSON for '{label}' must be a JSON object at the top level",
            details: $"Found {document.RootElement.ValueKind} at the top level. "
              + "Singleton JSON adapters expect an object shape, not an array or scalar."
          );
        }

        var presentFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in document.RootElement.EnumerateObject())
        {
          presentFields.Add(property.Name);
        }

        var missing = new List<string>();
        foreach (var required in _requiredFieldNames)
        {
          if (!presentFields.Contains(required))
          {
            missing.Add(required);
          }
        }
        if (missing.Count > 0)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.SchemaMismatch,
            message: $"Singleton JSON for '{label}' is missing required field(s): "
              + string.Join(", ", missing.Select(f => $"'{f}'")),
            details: $"Required by schema: {string.Join(", ", _requiredFieldNames.Select(f => $"'{f}'"))}. "
              + $"Present in data: {string.Join(", ", presentFields.Select(f => $"'{f}'"))}."
          );
        }
        return ValidationResult.Success();
      }
    });

  /// <inheritdoc/>
  /// <remarks>
  /// Deep inspection deserializes the full document into a
  /// <typeparamref name="T"/> instance — verifying every value is
  /// type-compatible with the schema, not just that the required
  /// field names are present. Use for critical inputs; the cost
  /// scales with file size.
  /// </remarks>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    FlowIO.LiftAsync<ValidationResult>(async ct =>
    {
      var label = typeof(T).Name;

      if (_filePath is not null && !File.Exists(_filePath))
      {
        return ValidationResult.Failure(
          catalogKey: label,
          errorType: ValidationErrorType.NotFound,
          message: $"Singleton JSON file not found at '{_filePath}'"
        );
      }

      if (_filePath is null)
      {
        var existsResult = await _medium.Exists().Run(ct).ConfigureAwait(false);
        if (existsResult is EffResult<bool>.Failure existsFailure)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.NotFound,
            message: $"Failed to probe existence for singleton JSON '{label}'",
            details: existsFailure.Error.Message
          );
        }
        if (!((EffResult<bool>.Success)existsResult).Value)
        {
          return ValidationResult.Failure(
            catalogKey: label,
            errorType: ValidationErrorType.NotFound,
            message: $"Singleton JSON medium reports no data for '{label}'"
          );
        }
      }

      Stream? stream = null;
      try
      {
        if (_filePath is not null)
        {
          stream = new FileStream(
            _filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true
          );
        }
        else
        {
          var streamResult = await _medium.ReadStream().Run(ct).ConfigureAwait(false);
          if (streamResult is EffResult<Stream>.Failure streamFailure)
          {
            return ValidationResult.Failure(
              catalogKey: label,
              errorType: ValidationErrorType.NotFound,
              message: $"Failed to open singleton JSON medium for '{label}'",
              details: streamFailure.Error.Message
            );
          }
          stream = ((EffResult<Stream>.Success)streamResult).Value;
        }
        _ = await JsonSerializer.DeserializeAsync<T>(stream, _options, ct).ConfigureAwait(false);
        return ValidationResult.Success();
      }
      catch (Exception ex)
      {
        return ValidationResult.Failure(
          catalogKey: label,
          errorType: ValidationErrorType.DeserializationError,
          message: $"Failed to deserialize singleton JSON for '{label}'",
          details: ex.Message
        );
      }
      finally
      {
        stream?.Dispose();
      }
    });

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => _medium.ProbeWriteTarget();

  /// <inheritdoc/>
  /// <remarks>
  /// Delegates to the underlying <see cref="IStorageMedium"/> when
  /// it implements <see cref="ISupportsFingerprint"/>; otherwise
  /// surfaces a FlowIO failure that the cache plan interprets as
  /// "fingerprint unknown" — the consuming step is treated as a
  /// cache miss rather than aborting pre-flight.
  /// </remarks>
  public FlowIO<string> Fingerprint() =>
    _medium is ISupportsFingerprint fingerprintable
      ? fingerprintable.Fingerprint()
      : FlowIO.Fail<string>(
        new RuntimeError.External(
          $"SingletonJsonAdapter.Fingerprint[{typeof(T).Name}]",
          new InvalidOperationException(
            $"Underlying storage medium '{_medium.GetType().Name}' does not implement "
              + "ISupportsFingerprint; this singleton JSON adapter cannot produce a leaf fingerprint."
          )
        )
      );
}

/// <summary>An adapter that reads and writes through one medium Core can reach.</summary>
internal interface IHasStorageMedium
{
  /// <summary>The medium.</summary>
  IStorageMedium Medium { get; }
}
