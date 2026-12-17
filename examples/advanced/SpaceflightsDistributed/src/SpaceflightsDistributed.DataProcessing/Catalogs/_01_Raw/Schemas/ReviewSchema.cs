using Flowthru.Data.Schema;

namespace SpaceflightsDistributed.DataProcessing.Catalogs._01_Raw.Schemas;

[FlowthruSchema]
public partial record ReviewSchema
{
  [SerializedLabel("shuttle_id")]
  public string ShuttleId { get; init; } = null!;

  [SerializedLabel("review_scores_rating")]
  public string ReviewScoresRating { get; init; } = null!;
}
