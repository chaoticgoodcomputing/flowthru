using Flowthru.Data.Catalog;

namespace SimpleEffectsExample.Data;

/// <summary>
/// Reporting data layer: Final formatted outputs — one file per US timezone.
/// </summary>
public partial class Catalog
{
  /// <summary>Eastern-time report (America/New_York).</summary>
  public IItem<string> EasternTimeReport =>
    Declare(
      Item.Of<string>("EasternTimeReport")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/eastern-time.txt"))
    );

  /// <summary>Central-time report (America/Chicago).</summary>
  public IItem<string> CentralTimeReport =>
    Declare(
      Item.Of<string>("CentralTimeReport")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/central-time.txt"))
    );

  /// <summary>Mountain-time report (America/Denver).</summary>
  public IItem<string> MountainTimeReport =>
    Declare(
      Item.Of<string>("MountainTimeReport")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/mountain-time.txt"))
    );

  /// <summary>Pacific-time report (America/Los_Angeles).</summary>
  public IItem<string> PacificTimeReport =>
    Declare(
      Item.Of<string>("PacificTimeReport")
        .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/pacific-time.txt"))
    );
}
