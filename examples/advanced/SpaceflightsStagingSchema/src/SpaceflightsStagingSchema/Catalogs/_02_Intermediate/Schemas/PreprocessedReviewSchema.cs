using Flowthru.Data.Schema;

namespace SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;

/// <summary>
/// Preprocessed review data with a decimal score parsed from the raw string form.
/// </summary>
[FlowthruSchema]
public partial record PreprocessedReviewSchema
{
  /// <summary>
  /// Auto-generated surrogate key. Reviews have no natural primary key in the
  /// raw data, so the database assigns one on insert. Declared explicitly
  /// (rather than as an EF shadow property) because the bulk save reads the
  /// row's own properties, not EF Core's change tracker.
  /// </summary>
  public int Id { get; init; }

  [SerializedLabel("shuttle_id")]
  public required string ShuttleId { get; init; }

  [SerializedLabel("review_scores_rating")]
  public required decimal ReviewScoresRating { get; init; }
}
