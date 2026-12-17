using Flowthru.Flow;
using SpaceflightsStagingSchema.Catalogs;
using SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;
using SpaceflightsStagingSchema.Flows.Conform.Steps;

namespace SpaceflightsStagingSchema.Flows.Conform;

/// <summary>
/// Conforms the three landed tables to production's foreign keys. Each
/// production item is staged: its step writes its table in the
/// <c>public_staging</c> schema, the
/// item's checks audit the rows there, and only then does Flowthru publish
/// them into <c>public</c>.
/// </summary>
public static class ConformFlow
{
  public static BuiltFlow Create(LandingCatalog landing, ProductionCatalog production)
  {
    return FlowBuilder.CreateFlow(
      "Conform",
      pipeline =>
      {
        pipeline.AddStep<
          IEnumerable<PreprocessedCompanySchema>,
          IEnumerable<PreprocessedCompanySchema>
        >(
          label: "ConformCompanies",
          transform: ConformCompaniesStep.Create(),
          inputs: landing.Companies,
          outputs: production.Companies
        );

        pipeline.AddStep<
          IEnumerable<PreprocessedShuttleSchema>,
          IEnumerable<PreprocessedCompanySchema>,
          IEnumerable<PreprocessedShuttleSchema>
        >(
          label: "ConformShuttles",
          transform: ConformShuttlesStep.Create(),
          inputs: (landing.Shuttles, production.Companies),
          outputs: production.Shuttles
        );

        pipeline.AddStep<
          IEnumerable<PreprocessedReviewSchema>,
          IEnumerable<PreprocessedShuttleSchema>,
          IEnumerable<PreprocessedReviewSchema>
        >(
          label: "ConformReviews",
          transform: ConformReviewsStep.Create(),
          inputs: (landing.Reviews, production.Shuttles),
          outputs: production.Reviews
        );
      }
    );
  }
}
