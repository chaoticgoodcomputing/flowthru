using Flowthru.Flow;
using Flowthru.Step.Python;
using RetailDataMultipipeline.Catalogs;

namespace RetailDataMultipipeline.Flows.Graphing;

/// <summary>
/// Produces three Plotly line charts (PNG) from the consolidated all-countries
/// weekly DTU dataset. Each node reads <see cref="CoreCatalog.AllCountriesWeeklyDtu"/>
/// and plots one metric (revenue, transactions, unique customers).
/// </summary>
public static class GraphingFlow
{
  public static BuiltFlow Create(CoreCatalog catalog, IPythonExecutor executor)
  {
    return FlowBuilder.CreateFlow(
      "Graphing",
      pipeline =>
      {
        pipeline.AddPythonStep(
          label: "PlotDollarsChart",
          module: "Flows.Graphing.Steps.plot_dtu_charts",
          function: "plot_dollars_chart",
          input: catalog.AllCountriesWeeklyDtu,
          output: catalog.DollarsChart,
          executor: executor
        );

        pipeline.AddPythonStep(
          label: "PlotTransactionsChart",
          module: "Flows.Graphing.Steps.plot_dtu_charts",
          function: "plot_transactions_chart",
          input: catalog.AllCountriesWeeklyDtu,
          output: catalog.TransactionsChart,
          executor: executor
        );

        pipeline.AddPythonStep(
          label: "PlotUsersChart",
          module: "Flows.Graphing.Steps.plot_dtu_charts",
          function: "plot_users_chart",
          input: catalog.AllCountriesWeeklyDtu,
          output: catalog.UsersChart,
          executor: executor
        );
      }
    );
  }
}
