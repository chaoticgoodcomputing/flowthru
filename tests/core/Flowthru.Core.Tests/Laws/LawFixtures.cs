using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Quality;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// The items Core's own item, view and step laws run on: a JSON file item
/// that declares built-in checks, and each view Core makes from it, over a
/// fresh directory per law.
/// </summary>
internal static class LawFixtures
{
  public static readonly TestRow[] Rows =
  [
    new TestRow { Id = 1, Name = "alpha" },
    new TestRow { Id = 2, Name = "beta" },
  ];

  /// <summary>The built-ins <see cref="DeclaredJson"/> declares, in order.</summary>
  public static readonly IReadOnlyList<string> DeclaredBuiltins =
  [
    BuiltinChecks.ShouldExist,
    BuiltinChecks.ShouldConformToSchema,
  ];

  /// <summary>A fresh directory under the temp folder.</summary>
  public static string FreshDirectory()
  {
    var dir = Path.Combine(Path.GetTempPath(), $"flowthru-core-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(dir);
    return dir;
  }

  /// <summary>Delete <paramref name="dir"/> if it exists.</summary>
  public static void Delete(string? dir)
  {
    if (dir is not null && Directory.Exists(dir))
      Directory.Delete(dir, recursive: true);
  }

  /// <summary>
  /// A declared, streamable, byte-addressable JSON item in
  /// <paramref name="dir"/> that declares <see cref="DeclaredBuiltins"/>.
  /// </summary>
  public static IItem<IEnumerable<TestRow>> DeclaredJson(string dir) =>
    TestItems.Bind(
      Item.Of<IEnumerable<TestRow>>("Rows")
        .CheckExists()
        .CheckConformsToSchema()
        .Streamable()
        .ByteAddressable()
        .Bind(b => b.Json().AtPath(Path.Combine(dir, "rows.json")))
    );

  /// <summary>A negotiation that settled on the streaming rung.</summary>
  public static Lazy<Validated<PreFlightError, BulkTransferDecision>> Streaming() =>
    new(
      () =>
        Validated<PreFlightError, BulkTransferDecision>.Pure(
          new BulkTransferDecision("laws", BulkTransferRung.Streaming, "laws")
        )
    );

  /// <summary>Compile a stream to its rows.</summary>
  public static async Task<object?> Collect<TRow>(FlowSource<TRow> source)
  {
    var result = await source.Compile().ToList().Run();
    return ((EffResult<IReadOnlyList<TRow>>.Success)result).Value;
  }

  /// <summary>An in-memory configuration whose keys a law can set after building items over it.</summary>
  public static IConfigurationRoot Configuration() =>
    new ConfigurationBuilder().AddInMemoryCollection().Build();

  /// <summary>A configuration item over <paramref name="root"/>'s <c>Settings</c> section.</summary>
  public static ConfigurationItem<LawSettings> ConfigurationItem(IConfigurationRoot root) =>
    new("Settings", root.GetSection("Settings"));

  /// <summary>Store a well-formed <c>Settings</c> section in <paramref name="root"/>.</summary>
  public static void StoreSettings(IConfigurationRoot root)
  {
    root["Settings:Enabled"] = "true";
    root["Settings:Retries"] = "3";
  }
}

/// <summary>The configuration section the configuration item laws bind.</summary>
public sealed class LawSettings
{
  public bool Enabled { get; set; }
  public int Retries { get; set; }
}
