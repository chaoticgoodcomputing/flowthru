using Flowthru.Step;
using SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Flows.Conform.Steps;

/// <summary>
/// Conforms landed reviews to production, keeping those whose
/// <c>ShuttleId</c> exists in production's shuttles.
/// </summary>
/// <remarks>
/// Production's foreign key <c>Reviews.ShuttleId → Shuttles.Id</c> rejects
/// orphan rows, including reviews of shuttles <c>ConformShuttles</c> left
/// out; this step trims them before the publish.
/// </remarks>
[FlowthruStep]
public static class ConformReviewsStep
{
  public static Func<
    (
      IEnumerable<PreprocessedReviewSchema> Reviews,
      IEnumerable<PreprocessedShuttleSchema> Shuttles
    ),
    IEnumerable<PreprocessedReviewSchema>
  > Create() =>
    input =>
    {
      var validShuttleIds = new HashSet<string>(input.Shuttles.Select(s => s.Id));
      return input.Reviews.Where(r => validShuttleIds.Contains(r.ShuttleId));
    };
}
