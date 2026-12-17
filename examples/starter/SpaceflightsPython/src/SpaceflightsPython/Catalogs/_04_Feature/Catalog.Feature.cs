using Flowthru.Data.Catalog;

namespace SpaceflightsPython.Catalogs;

/// <summary>
/// Feature data layer: Engineered features for ML.
/// This layer contains datasets derived from the primary layer, transformed into features suitable for model training.
/// </summary>
public partial class Catalog
{
  // TODO: Add feature datasets here as they are created
  // Example:
  // public IItem<IEnumerable<FeatureSchema>> Features =>
  //   Declare(Item.Of<IEnumerable<FeatureSchema>>("Features")
  //     .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("04_Feature/features.csv")));
}
