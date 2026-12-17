using Flowthru.Step;
using SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Flows.Conform.Steps;

/// <summary>
/// Conforms landed shuttles to production, keeping those whose
/// <c>CompanyId</c> exists in production's companies.
/// </summary>
/// <remarks>
/// <para>
/// Conforming is <strong>not identity</strong>: production's foreign key
/// <c>Shuttles.CompanyId → Companies.Id</c> rejects orphan rows. This step
/// filters them out so the publish succeeds. <c>landing</c> is the
/// unconstrained scratchpad, <c>public</c> the integrity-enforced system of
/// record, and this step is the gate between them.
/// </para>
/// <para>
/// Taking production's companies as an input both supplies the rows for the
/// filter and orders this step after companies are published.
/// </para>
/// </remarks>
[FlowthruStep]
public static class ConformShuttlesStep
{
  public static Func<
    (
      IEnumerable<PreprocessedShuttleSchema> Shuttles,
      IEnumerable<PreprocessedCompanySchema> Companies
    ),
    IEnumerable<PreprocessedShuttleSchema>
  > Create() =>
    input =>
    {
      var validCompanyIds = new HashSet<string>(input.Companies.Select(c => c.Id));
      return input.Shuttles.Where(s => validCompanyIds.Contains(s.CompanyId));
    };
}
