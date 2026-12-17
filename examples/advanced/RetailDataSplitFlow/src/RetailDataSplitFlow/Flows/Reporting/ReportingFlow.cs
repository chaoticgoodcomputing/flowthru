using Flowthru.Flow;
using RetailDataMultipipeline.Catalogs;
using RetailDataMultipipeline.Catalogs._02_Intermediate.Schemas;
using RetailDataMultipipeline.Catalogs._08_Reporting.Schemas;
using RetailDataMultipipeline.Flows.Reporting.Steps;

namespace RetailDataMultipipeline.Flows.Reporting;

/// <summary>
/// Produces reporting outputs from the consolidated retail transaction dataset.
/// </summary>
public static class ReportingFlow
{
  public static BuiltFlow Create(CoreCatalog catalog)
  {
    return FlowBuilder.CreateFlow(
      "Reporting",
      pipeline =>
      {
        pipeline.AddStep<
          IEnumerable<RetailTransactionIntermediateSchema>,
          IEnumerable<CountryTransactionSummarySchema>
        >(
          label: "SummarizeByCountry",
          transform: SummarizeByCountryStep.Create(),
          inputs: catalog.AllRetailTransactions,
          outputs: catalog.CountryTransactionSummary
        );
      }
    );
  }
}
