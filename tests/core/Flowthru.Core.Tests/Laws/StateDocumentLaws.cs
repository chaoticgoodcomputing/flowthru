using System.Text.Json.Nodes;
using Flowthru.Caching;
using Flowthru.Core.Tests.State;
using Flowthru.State;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.State;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// Runs <see cref="IDocumentUpgraderLaws"/> against Core's
/// <see cref="CacheManifestUpgrader"/>: it upgrades a version 3 manifest
/// whose invalid-item marks have moved out, and refuses one still holding
/// them.
/// </summary>
[LawsSubject(typeof(CacheManifestUpgrader))]
[TestFixture]
public class CacheManifestUpgraderLaws : IDocumentUpgraderLaws
{
  protected override IDocumentUpgrader CreateUpgrader() => new CacheManifestUpgrader();

  protected override JsonObject SampleDocument =>
    Manifest(new JsonObject { ["Value"] = "F1", ["RecordedAt"] = "2026-12-01T00:00:00+00:00" });

  protected override JsonObject? UnupgradableDocument =>
    Manifest(
      new JsonObject
      {
        ["Value"] = "F1",
        ["RecordedAt"] = "2026-12-01T00:00:00+00:00",
        ["Invalid"] = new JsonObject
        {
          ["CheckId"] = "rating",
          ["CheckLabel"] = "rating should not be negative",
          ["Detail"] = "1 row failed",
          ["RecordedAt"] = "2026-12-01T00:00:00+00:00",
        },
      }
    );

  private static JsonObject Manifest(JsonObject item) =>
    new()
    {
      ["SchemaVersion"] = CacheManifestSchema.LastVersionWithInvalidMarks,
      ["Steps"] = new JsonObject(),
      ["Items"] = new JsonObject { ["Mid"] = item },
    };
}

/// <summary>
/// Runs <see cref="IDocumentUpgraderLaws"/> against Core's
/// <see cref="RecordedMetadataOwnershipUpgrader"/>: version 1 recorded
/// metadata gains an empty ownership section.
/// </summary>
[LawsSubject(typeof(RecordedMetadataOwnershipUpgrader))]
[TestFixture]
public class RecordedMetadataOwnershipUpgraderLaws : IDocumentUpgraderLaws
{
  protected override IDocumentUpgrader CreateUpgrader() => new RecordedMetadataOwnershipUpgrader();

  protected override JsonObject SampleDocument =>
    new() { ["SchemaVersion"] = 1, ["InvalidItems"] = new JsonObject() };
}

/// <summary>
/// Runs <see cref="IDocumentUpgraderLaws"/> against Core's
/// <see cref="RecordedMetadataMarkFailuresUpgrader"/>: each version 2 mark
/// becomes a mark keyed by the check it failed, and a mark naming no check
/// can't be keyed.
/// </summary>
[LawsSubject(typeof(RecordedMetadataMarkFailuresUpgrader))]
[TestFixture]
public class RecordedMetadataMarkFailuresUpgraderLaws : IDocumentUpgraderLaws
{
  protected override IDocumentUpgrader CreateUpgrader() =>
    new RecordedMetadataMarkFailuresUpgrader();

  protected override JsonObject SampleDocument =>
    Metadata(
      new JsonObject
      {
        ["CheckId"] = "rating",
        ["CheckLabel"] = "rating should not be negative",
        ["Detail"] = "1 row failed",
        ["RecordedAt"] = "2026-12-01T00:00:00+00:00",
      }
    );

  protected override JsonObject? UnupgradableDocument =>
    Metadata(
      new JsonObject { ["CheckLabel"] = "no id", ["RecordedAt"] = "2026-12-01T00:00:00+00:00" }
    );

  private static JsonObject Metadata(JsonObject mark) =>
    new()
    {
      ["SchemaVersion"] = 2,
      ["OwnedNamespaces"] = new JsonObject(),
      ["InvalidItems"] = new JsonObject { ["Mid"] = mark },
    };
}

/// <summary>
/// Runs <see cref="IDocumentUpgraderLaws"/> against Core's
/// <see cref="RecordedMetadataTableOwnershipUpgrader"/>: version 3 recorded
/// metadata gains an empty table-ownership section, and a namespace record
/// that isn't an object can't be upgraded.
/// </summary>
[LawsSubject(typeof(RecordedMetadataTableOwnershipUpgrader))]
[TestFixture]
public class RecordedMetadataTableOwnershipUpgraderLaws : IDocumentUpgraderLaws
{
  protected override IDocumentUpgrader CreateUpgrader() =>
    new RecordedMetadataTableOwnershipUpgrader();

  protected override JsonObject SampleDocument =>
    Metadata(
      new JsonObject
      {
        ["Namespace"] = "schema \"staging\"",
        ["ObjectId"] = "16385",
        ["Catalog"] = "Warehouse",
        ["Item"] = "Orders.Staging",
        ["Store"] = "EFCoreStorageAdapter`1",
        ["Origin"] = "Created",
        ["RecordedAt"] = "2026-12-01T00:00:00+00:00",
      }
    );

  protected override JsonObject? UnupgradableDocument => Metadata(JsonValue.Create("nope")!);

  private static JsonObject Metadata(JsonNode record) =>
    new()
    {
      ["SchemaVersion"] = 3,
      ["InvalidItems"] = new JsonObject(),
      ["OwnedNamespaces"] = new JsonObject { ["pg|db|staging"] = record },
    };
}

/// <summary>Runs <see cref="IDocumentUpgraderLaws"/> against the test double <see cref="RenameUpgrader"/>.</summary>
[TestFixture]
public class RenameUpgraderLaws : IDocumentUpgraderLaws
{
  protected override IDocumentUpgrader CreateUpgrader() => new RenameUpgrader(1, "rows", "cells");

  protected override JsonObject SampleDocument =>
    new() { ["SchemaVersion"] = 1, ["rows"] = new JsonArray(1, 2) };

  protected override JsonObject? UnupgradableDocument => new() { ["SchemaVersion"] = 1 };
}

/// <summary>Runs <see cref="IVersionedDocumentLaws"/> against the test double <see cref="FileDocument"/>.</summary>
[TestFixture]
public class FileDocumentLaws : IVersionedDocumentLaws
{
  private string _directory = null!;

  [SetUp]
  public void CreateDirectory() =>
    _directory = Directory
      .CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"flowthru-document-laws-{Guid.NewGuid():N}")
      )
      .FullName;

  [TearDown]
  public void RemoveDirectory() => Directory.Delete(_directory, recursive: true);

  protected override IVersionedDocument CreateDocument() =>
    new FileDocument(Path.Combine(_directory, "sheets.json"), current: 3);

  protected override JsonObject SampleDocument =>
    new() { ["SchemaVersion"] = 3, ["values"] = new JsonArray(1, 2) };

  protected override JsonObject OtherDocument =>
    new()
    {
      ["SchemaVersion"] = 3,
      ["sheets"] = new JsonObject { ["a"] = "b" },
    };
}
