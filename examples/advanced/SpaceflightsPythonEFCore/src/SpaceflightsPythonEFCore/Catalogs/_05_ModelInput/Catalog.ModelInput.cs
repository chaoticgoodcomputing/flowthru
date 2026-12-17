using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Model input data layer: Train/test splits.
/// Written and consumed by the Python DataScience pipeline (transient, memory-only).
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<XValues>> XTest =>
    Declare(Item.Of<IEnumerable<XValues>>("XTest").Bind(b => b.Memory()));

  public IItem<IEnumerable<XValues>> XTrain =>
    Declare(Item.Of<IEnumerable<XValues>>("XTrain").Bind(b => b.Memory()));

  public IItem<IEnumerable<YValues>> YTest =>
    Declare(Item.Of<IEnumerable<YValues>>("YTest").Bind(b => b.Memory()));

  public IItem<IEnumerable<YValues>> YTrain =>
    Declare(Item.Of<IEnumerable<YValues>>("YTrain").Bind(b => b.Memory()));
}
