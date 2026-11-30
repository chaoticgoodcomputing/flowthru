using System.Text;
using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Data.Quality;

/// <summary>
/// One row of the checks × timings matrix (ADR 0013): a declared check, its
/// item's role in the flows, and the timings it resolves to in the selected
/// environment.
/// </summary>
/// <param name="ItemLabel">The item's catalog label.</param>
/// <param name="CheckLabel">The check's "should" label.</param>
/// <param name="Kind">What the check judges.</param>
/// <param name="Declared">The check's <c>at:</c>.</param>
/// <param name="Role">The item's role in the flows.</param>
/// <param name="Possible">Every timing that can happen for the check on this item.</param>
/// <param name="Resolved">The timings the check runs at, and the ones it asked for but can't have.</param>
public sealed record CheckTimingRow(
  string ItemLabel,
  string CheckLabel,
  CheckKind Kind,
  CheckAt Declared,
  ItemRole Role,
  CheckAt Possible,
  ResolvedTimings Resolved
);

/// <summary>
/// The resolved checks × timings matrix of a flow (ADR 0013). It differs per
/// environment, because binding traits do, so it's shown
/// (<c>flowthru catalog list --env &lt;name&gt;</c>) rather than written in code.
/// </summary>
public static class CheckMatrix
{
  private static readonly (CheckAt Timing, string Code, string Name)[] Columns =
  [
    (CheckAt.PreFlightSample, "PS", "PreFlightSample"),
    (CheckAt.PreFlightFull, "PF", "PreFlightFull"),
    (CheckAt.BeforeWrite, "BW", "BeforeWrite"),
    (CheckAt.AfterWrite, "AW", "AfterWrite"),
    (CheckAt.BeforeRead, "BR", "BeforeRead"),
    (CheckAt.OnDemand, "OD", "OnDemand"),
  ];

  /// <summary>
  /// One row per check declared on an item <paramref name="flow"/> reads or
  /// writes, in step order: the item's declared built-ins in chain order,
  /// then its declared checks in declaration order.
  /// </summary>
  public static IReadOnlyList<CheckTimingRow> Of(BuiltFlow flow)
  {
    ArgumentNullException.ThrowIfNull(flow);
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var rows = new List<CheckTimingRow>();
    foreach (var item in flow.Steps.SelectMany(s => s.Inputs.Concat(s.Outputs)))
    {
      // An item that declares only built-ins has rows too (ADR 0012, opt-in).
      if (item is not ICheckedItem checkedItem || !seen.Add(item.Label))
        continue;
      rows.AddRange(checkedItem.ResolveTimings(written.Contains(item.Label)));
    }
    return rows;
  }

  /// <summary>
  /// Render <paramref name="rows"/> as a text table: one line per check, one
  /// column per timing, grouped by item.
  /// </summary>
  public static string Render(IReadOnlyList<CheckTimingRow> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    var text = new StringBuilder();
    text.Append("Columns: ")
      .AppendJoin(", ", Columns.Select(c => $"{c.Code} = {c.Name}"))
      .Append('\n');
    text.Append("Cells: ● runs, ○ possible but not selected, - can't happen, ")
      .Append("! asked for but can't happen\n\n");
    if (rows.Count == 0)
      return text.Append("No item in the flows declares checks.\n").ToString();

    var width = Math.Max(
      rows.Max(r => r.CheckLabel.Length + 2),
      rows.Max(r => r.ItemLabel.Length + Describe(r.Role).Length + 3)
    );
    text.Append(new string(' ', width + 2))
      .AppendJoin(" ", Columns.Select(c => c.Code))
      .Append('\n');
    foreach (var item in rows.GroupBy(r => r.ItemLabel))
    {
      text.Append($"{item.Key} ({Describe(item.First().Role)})\n");
      foreach (var row in item)
      {
        text.Append("  ").Append(row.CheckLabel.PadRight(width)).Append(' ');
        text.AppendJoin("  ", Columns.Select(c => Cell(row, c.Timing)));
        text.Append('\n');
      }
    }
    return text.ToString();
  }

  private static string Cell(CheckTimingRow row, CheckAt timing) =>
    (row.Resolved.At & timing) != 0 ? "●"
    : (row.Resolved.Unhonored & timing) != 0 ? "!"
    : (row.Possible & timing) != 0 ? "○"
    : "-";

  private static string Describe(ItemRole role) =>
    role switch
    {
      ItemRole.Configuration => "configuration",
      ItemRole.Unwritten => "not written by the flows",
      ItemRole.Written => "written by the flows",
      ItemRole.Memory => "in memory",
    };
}
