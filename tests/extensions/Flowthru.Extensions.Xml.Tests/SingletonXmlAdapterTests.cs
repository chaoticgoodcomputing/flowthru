using System.Xml.Serialization;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Xml;
using Flowthru.Extensions.Xml.Tests.Fixtures;
using Flowthru.Prelude;

namespace Flowthru.Extensions.Xml.Tests;

/// <summary>
/// Direct exercises of <see cref="SingletonXmlAdapter{T}"/> over a
/// temporary directory. Validates round-trip, atomic-write semantics,
/// and the inspect-side reporting of missing files / parse errors.
/// </summary>
[TestFixture]
[Category("Xml")]
public class SingletonXmlAdapterTests
{
  private string _tempDir = null!;
  private string _filePath = null!;
  private XmlSerializer _serializer = null!;

  [SetUp]
  public void SetUp()
  {
    _tempDir = Path.Combine(Path.GetTempPath(), $"flowthru_xml_singleton_{Guid.NewGuid():N}");
    Directory.CreateDirectory(_tempDir);
    _filePath = Path.Combine(_tempDir, "item.xml");
    _serializer = new XmlSerializer(typeof(XmlTestItem));
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_tempDir))
      Directory.Delete(_tempDir, recursive: true);
  }

  // ── Save + Load ───────────────────────────────────────────────────────────

  [Test]
  public async Task SaveAndLoad_RoundTrip_PreservesData()
  {
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);
    var original = new XmlTestItem { Name = "RoundTrip", Count = 99 };

    await adapter.Save(original).Run();
    var result = await adapter.Load().Run();

    var loaded = ((EffResult<XmlTestItem>.Success)result).Value;
    Assert.That(loaded.Name, Is.EqualTo("RoundTrip"));
    Assert.That(loaded.Count, Is.EqualTo(99));
  }

  [Test]
  public async Task Save_OverwritesExistingFile()
  {
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);
    await adapter.Save(new XmlTestItem { Name = "First", Count = 1 }).Run();
    await adapter.Save(new XmlTestItem { Name = "Second", Count = 2 }).Run();

    var result = await adapter.Load().Run();
    var loaded = ((EffResult<XmlTestItem>.Success)result).Value;
    Assert.That(loaded.Name, Is.EqualTo("Second"));
    Assert.That(loaded.Count, Is.EqualTo(2));
  }

  [Test]
  public async Task Save_CreatesParentDirectoryIfMissing()
  {
    var nestedPath = Path.Combine(_tempDir, "nested", "deeper", "item.xml");
    Assert.That(
      Directory.Exists(Path.GetDirectoryName(nestedPath)!),
      Is.False,
      "Precondition: parent directory must not exist yet."
    );

    var adapter = new SingletonXmlAdapter<XmlTestItem>(nestedPath);
    var result = await adapter.Save(new XmlTestItem { Name = "Deep", Count = 5 }).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(File.Exists(nestedPath), Is.True);
  }

  // ── ProbeSample ────────────────────────────────────────────────────────

  [Test]
  public async Task ProbeSample_FileExists_ReturnsValidResult()
  {
    WriteXml(new XmlTestItem { Name = "Alpha", Count = 1 });
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);
    var result = await adapter.ProbeSample(1).Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.IsValid, Is.True);
  }

  [Test]
  public async Task ProbeSample_MissingFile_ReturnsInvalidResult()
  {
    var adapter = new SingletonXmlAdapter<XmlTestItem>(Path.Combine(_tempDir, "missing.xml"));
    var result = await adapter.ProbeSample(1).Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.IsValid, Is.False);
    Assert.That(
      validation.Errors,
      Has.Some.Matches<ValidationError>(e => e.ErrorType == ValidationErrorType.NotFound)
    );
  }

  [Test]
  public async Task ProbeSample_MalformedFile_ReturnsDeserializationError()
  {
    File.WriteAllText(_filePath, "<<<not valid xml>>>");
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);

    var result = await adapter.ProbeSample(1).Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.IsValid, Is.False);
    Assert.That(
      validation.Errors,
      Has.Some.Matches<ValidationError>(e =>
        e.ErrorType == ValidationErrorType.DeserializationError
      )
    );
  }

  // ── ProbeWriteTarget ─────────────────────────────────────────────────────────

  [Test]
  public async Task ProbeWriteTarget_WritableDirectory_ReturnsSuccess()
  {
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);
    var result = await adapter.ProbeWriteTarget().Run();
    var validation = ((EffResult<ValidationResult>.Success)result).Value;
    Assert.That(validation.IsValid, Is.True);
  }

  // ── required ─────────────────────────────────────────────────────────────

  [Test]
  public async Task Load_MissingRequiredElement_FailsInsteadOfDefaulting()
  {
    File.WriteAllText(
      _filePath,
      """<RequiredItem id="1"><display-name>a</display-name></RequiredItem>"""
    );

    var result = await new SingletonXmlAdapter<XmlRequiredItem>(_filePath).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<XmlRequiredItem>.Failure>());
    Assert.That(((EffResult<XmlRequiredItem>.Failure)result).Error.Message, Does.Contain("Count"));
  }

  [Test]
  public async Task Load_MissingRequiredAttribute_FailsInsteadOfDefaulting()
  {
    File.WriteAllText(
      _filePath,
      """<RequiredItem><display-name>a</display-name><Count>2</Count></RequiredItem>"""
    );

    var result = await new SingletonXmlAdapter<XmlRequiredItem>(_filePath).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<XmlRequiredItem>.Failure>());
    Assert.That(((EffResult<XmlRequiredItem>.Failure)result).Error.Message, Does.Contain("id"));
  }

  [Test]
  public async Task Load_AllRequiredPresent_LoadsWithoutTheOptionalOnes()
  {
    File.WriteAllText(
      _filePath,
      """<RequiredItem id="1"><display-name>a</display-name><Count>2</Count></RequiredItem>"""
    );

    var result = await new SingletonXmlAdapter<XmlRequiredItem>(_filePath).Load().Run();

    var loaded = ((EffResult<XmlRequiredItem>.Success)result).Value;
    Assert.That(
      (loaded.Id, loaded.Name, loaded.Count, loaded.Note),
      Is.EqualTo((1, "a", 2, (string?)null))
    );
  }

  [Test]
  public async Task Load_ARequiredChoice_IsSatisfiedByAnyOfItsElements()
  {
    File.WriteAllText(_filePath, """<Owner><Dog><Name>Rex</Name></Dog></Owner>""");

    var result = await new SingletonXmlAdapter<XmlChoiceItem>(_filePath).Load().Run();

    var loaded = ((EffResult<XmlChoiceItem>.Success)result).Value;
    Assert.That(loaded.Pet, Is.InstanceOf<XmlDog>());
  }

  [Test]
  public async Task Load_ARequiredChoiceWithNoneOfItsElements_Fails()
  {
    File.WriteAllText(_filePath, """<Owner />""");

    var result = await new SingletonXmlAdapter<XmlChoiceItem>(_filePath).Load().Run();

    Assert.That(result, Is.InstanceOf<EffResult<XmlChoiceItem>.Failure>());
    Assert.That(
      ((EffResult<XmlChoiceItem>.Failure)result).Error.Message,
      Does.Contain("Cat").And.Contain("Dog")
    );
  }

  // ── staged writes ────────────────────────────────────────────────────────

  [Test]
  public async Task Save_StagesUnderTheSharedHiddenName_ThatPreFlightSweeps()
  {
    // A crash mid-save leaves the staging file; it must carry the name the
    // staged-leftover sweep recognizes, and the adapter must offer the sweep.
    var leftover = Path.Combine(_tempDir, ".item.xml.flowthru-staged-0123");
    File.WriteAllText(leftover, "<half");
    var adapter = new SingletonXmlAdapter<XmlTestItem>(_filePath);

    await adapter.Save(new XmlTestItem { Name = "a", Count = 1 }).Run();
    Assert.That(adapter, Is.InstanceOf<ISupportsStagedLeftoverCleanup>());
    await ((ISupportsStagedLeftoverCleanup)adapter)
      .RemoveStagedLeftovers(DateTimeOffset.MaxValue)
      .Run();

    Assert.That(
      Directory.GetFiles(_tempDir).Select(Path.GetFileName),
      Is.EqualTo(new[] { "item.xml" })
    );
  }

  // ── any medium ───────────────────────────────────────────────────────────

  [Test]
  public async Task AnyMedium_RoundTripsTheDocument()
  {
    var medium = new BufferMedium();
    var adapter = new SingletonXmlAdapter<XmlTestItem>(medium);

    Assert.That(((EffResult<bool>.Success)await adapter.Exists().Run()).Value, Is.False);
    await adapter.Save(new XmlTestItem { Name = "remote", Count = 5 }).Run();
    var loaded = ((EffResult<XmlTestItem>.Success)await adapter.Load().Run()).Value;
    var probed = ((EffResult<ValidationResult>.Success)await adapter.ProbeAllRows().Run()).Value;

    Assert.That(loaded.Name, Is.EqualTo("remote"));
    Assert.That(loaded.Count, Is.EqualTo(5));
    Assert.That(probed.IsValid, Is.True);
  }

  [Test]
  public async Task AnyMedium_WithNothingStored_ProbesAsNotFound()
  {
    var adapter = new SingletonXmlAdapter<XmlTestItem>(new BufferMedium());

    var probed = ((EffResult<ValidationResult>.Success)await adapter.ProbeSample(1).Run()).Value;

    Assert.That(probed.IsValid, Is.False);
    Assert.That(probed.Errors.Single().ErrorType, Is.EqualTo(ValidationErrorType.NotFound));
  }

  /// <summary>A medium that keeps its bytes in memory, standing in for a remote one.</summary>
  private sealed class BufferMedium : IStorageMedium
  {
    public global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult> ProbeWriteTarget() =>
      global::Flowthru.Prelude.FlowIO<global::Flowthru.Data.Storage.ValidationResult>.Pure(
        global::Flowthru.Data.Storage.ValidationResult.Success()
      );

    public IReadOnlyList<global::Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies =>
      [];

    private byte[]? _bytes;

    public StorageTraits Traits => new();

    public FlowIO<Stream> ReadStream() =>
      FlowIO.Lift<Stream>(
        () => new MemoryStream(_bytes ?? throw new FileNotFoundException("nothing stored"))
      );

    public FlowIO<FlowUnit> WriteStream(Stream stream) =>
      FlowIO.Lift(() =>
      {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        _bytes = copy.ToArray();
        return FlowUnit.Default;
      });

    public FlowIO<bool> Exists() => FlowIO.Lift(() => _bytes is not null);
  }

  // ── Helpers ───────────────────────────────────────────────────────────────

  private void WriteXml(XmlTestItem item)
  {
    using var writer = new StreamWriter(_filePath);
    _serializer.Serialize(writer, item);
  }
}
