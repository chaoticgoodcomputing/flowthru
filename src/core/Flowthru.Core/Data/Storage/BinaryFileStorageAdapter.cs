using Flowthru.Prelude;

namespace Flowthru.Data.Storage;

/// <summary>
/// Storage adapter for binary files with <see cref="byte"/>-array
/// content. Direct <see cref="IStorageAdapter{T}"/> implementation —
/// the medium × format × container composition isn't useful for the
/// raw "load file → byte[], save byte[] → file" path.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Use cases.</strong> PNG/JPG images, PDFs, serialized
/// binary blobs, anything where the payload is just a byte buffer
/// and the schema lives in the data itself.
/// </para>
/// </remarks>
public sealed class BinaryFileStorageAdapter : IStorageAdapter<byte[]>, ISupportsFingerprint
{
  private readonly string _filePath;
  private readonly FileStorageMedium _fingerprintProbe;

  public BinaryFileStorageAdapter(string filePath)
  {
    _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
    _fingerprintProbe = new FileStorageMedium(filePath);
  }

  /// <inheritdoc/>
  public StorageTraits Traits => new();

  /// <inheritdoc/>
  public FlowIO<byte[]> Load() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (!File.Exists(_filePath))
          throw new FileNotFoundException($"Binary file not found: {_filePath}");
        return await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
      },
      source: $"BinaryFileStorageAdapter.Load[{_filePath}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(byte[] data) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
          Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(_filePath, data, ct).ConfigureAwait(false);
        return FlowUnit.Default;
      },
      source: $"BinaryFileStorageAdapter.Save[{_filePath}]"
    );

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => FlowIO.Lift(() => File.Exists(_filePath));

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (!File.Exists(_filePath))
          return ValidationResult.Failure(
            catalogKey: Path.GetFileName(_filePath),
            errorType: ValidationErrorType.NotFound,
            message: $"Binary file not found: {_filePath}"
          );

        try
        {
          await using var stream = File.OpenRead(_filePath);
          return ValidationResult.Success();
        }
        catch (Exception ex)
        {
          return ValidationResult.Failure(
            catalogKey: Path.GetFileName(_filePath),
            errorType: ValidationErrorType.NotFound,
            message: $"Binary file is not accessible: {_filePath}",
            details: ex.Message
          );
        }
      },
      source: $"BinaryFileStorageAdapter.ProbeSample[{_filePath}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (!File.Exists(_filePath))
          return ValidationResult.Failure(
            catalogKey: Path.GetFileName(_filePath),
            errorType: ValidationErrorType.NotFound,
            message: $"Binary file not found: {_filePath}"
          );

        try
        {
          await File.ReadAllBytesAsync(_filePath, ct).ConfigureAwait(false);
          return ValidationResult.Success();
        }
        catch (Exception ex)
        {
          return ValidationResult.Failure(
            catalogKey: Path.GetFileName(_filePath),
            errorType: ValidationErrorType.DeserializationError,
            message: $"Failed to read binary file: {_filePath}",
            details: ex.Message
          );
        }
      },
      source: $"BinaryFileStorageAdapter.ProbeAllRows[{_filePath}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(
      ct => LocalFileWriteProbe.ProbeAsync(_filePath, ct),
      source: $"BinaryFileStorageAdapter.ProbeWriteTarget[{_filePath}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// File-backed adapter — fingerprint reuses the same mtime+size
  /// derivation as <see cref="FileStorageMedium.Fingerprint"/>.
  /// </remarks>
  public FlowIO<string> Fingerprint() => _fingerprintProbe.Fingerprint();
}
