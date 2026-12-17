using Flowthru.Data.Catalog;
using SpaceflightsPython.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsPython.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables"). Transient (memory only).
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
