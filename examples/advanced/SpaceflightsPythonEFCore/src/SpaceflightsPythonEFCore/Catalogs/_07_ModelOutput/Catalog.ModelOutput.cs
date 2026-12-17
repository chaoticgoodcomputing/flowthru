using Flowthru.Data.Catalog;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SpaceflightsPythonEFCore.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Model output data layer.
/// </summary>
public partial class Catalog
{
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Check(condition: m => m.MeanAbsoluteError >= 0, label: "mean error should not be negative")
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
        .Check(condition: m => m.R2Score <= 1, label: "r2 score should be at most 1")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_metrics.json"))
    );

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckWriteTarget()
        .CheckEach(
          condition: p => double.IsFinite(p.Actual) && double.IsFinite(p.Predicted),
          label: "predictions should be finite"
        )
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable().WithSave(BulkSavePredictions))
    );

  private static async Task BulkSavePredictions(
    SpaceflightsDbContext ctx,
    IEnumerable<ModelPredictions> data,
    CancellationToken ct
  )
  {
    await ctx.Database.ExecuteSqlRawAsync("DELETE FROM \"ModelPredictions\"", ct);

    foreach (var chunk in data.Chunk(500))
    {
      var valueClauses = string.Join(", ", chunk.Select((_, i) => $"(@a{i}, @p{i})"));
      var parameters = chunk
        .SelectMany(
          (row, i) =>
            new SqliteParameter[] { new($"@a{i}", row.Actual), new($"@p{i}", row.Predicted) }
        )
        .ToArray<object>();

#pragma warning disable EF1002
      await ctx.Database.ExecuteSqlRawAsync(
        $"INSERT INTO \"ModelPredictions\" (\"Actual\", \"Predicted\") VALUES {valueClauses}",
        parameters,
        ct
      );
#pragma warning restore EF1002
    }
  }
}
