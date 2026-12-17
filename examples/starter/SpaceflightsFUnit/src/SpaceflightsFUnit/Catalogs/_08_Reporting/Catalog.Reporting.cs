using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using Plotly.NET;
using SpaceflightsFUnit.Catalogs._08_Reporting.Schemas;

namespace SpaceflightsFUnit.Catalogs;

/// <summary>
/// Reporting data layer: Ad hoc descriptive cuts and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ShuttleCapacityReport>> ShuttleCapacityReport =>
    Declare(
      Item.Of<IEnumerable<ShuttleCapacityReport>>("ShuttleCapacityReport")
        .Check(
          condition: r => r.DuplicateValues(s => s.ShuttleType).MustBe(0),
          label: "shuttle types should be unique"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/shuttle_capacity_report.json"))
    );

  // Charts are final outputs that nothing in the run reads, so the implicit
  // in-memory binding (for intermediates only) doesn't apply. They're bound
  // to memory explicitly, which is what the vanilla starter does.
  public IItem<GenericChart> ShuttlePassengerCapacityChart =>
    Declare(Item.Of<GenericChart>("ShuttlePassengerCapacityChart").Bind(b => b.Memory()));

  public IItem<GenericChart> ConfusionMatrixChart =>
    Declare(Item.Of<GenericChart>("ConfusionMatrixChart").Bind(b => b.Memory()));

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(ShuttleCapacityReport))]
  public class ShuttleCapacityReportTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/shuttle_capacity_report_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/shuttle_capacity_report_duplicate_type.json")]
    [Fails(label: "shuttle types should be unique")]
    public void DuplicateType_FailsUniqueness() { }
  }
#endif
}
