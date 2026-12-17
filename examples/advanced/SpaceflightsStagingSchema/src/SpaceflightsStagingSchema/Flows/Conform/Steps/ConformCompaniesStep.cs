using Flowthru.Step;
using SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Flows.Conform.Steps;

/// <summary>
/// Conforms landed companies to production. The transform is identity: the
/// write goes to production's staging table, is audited there, and is then
/// published into production, where <c>Companies.Id</c> is the primary key.
/// </summary>
[FlowthruStep]
public static class ConformCompaniesStep
{
  public static Func<
    IEnumerable<PreprocessedCompanySchema>,
    IEnumerable<PreprocessedCompanySchema>
  > Create() => rows => rows;
}
