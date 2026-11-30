using System.Text;
using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Data.Quality;

/// <summary>What a row of the checks × timings matrix is about.</summary>
public enum CheckMatrixEntry
{
  /// <summary>A check declared on an item, built-ins included.</summary>
  Check = 0,

  /// <summary>An observation declared on an item (ADR 0017): a value, never a gate.</summary>
  Observation = 1,

  /// <summary>
  /// A check a binding contributed on a shared resource (ADR 0012), listed
  /// once per resource and label however many items contribute it.
  /// </summary>
  ResourceCheck = 2,
}

/// <summary>
/// One row of the checks × timings matrix (ADR 0013): a declared check,
/// observation or resource check, its item's role in the flows, and the
/// timings it resolves to in the selected environment.
/// </summary>
/// <param name="ItemLabel">The item's catalog label; for a resource check, the resource's name.</param>
/// <param name="CheckLabel">The check's "should" label, or the observation's label.</param>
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
)
{
  /// <summary>
  /// What the row is about. An observation's <see cref="Kind"/> is
  /// <see cref="CheckKind.Dataset"/> (its timings narrow like a dataset
  /// check's). A resource check has no item: its <see cref="Kind"/> is
  /// <see cref="CheckKind.Value"/> and its <see cref="Role"/>
  /// <see cref="ItemRole.Unwritten"/>.
  /// </summary>
  public CheckMatrixEntry Entry { get; init; } = CheckMatrixEntry.Check;
}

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
  /// First one row per resource check the items' bindings contribute, once
  /// per resource and label (pre-flight runs them at the head of the chain).
  /// Then one row per check and observation declared on an item
  /// <paramref name="flow"/> reads or writes, in step order: the item's
  /// declared built-ins in chain order, its declared checks in declaration
  /// order, then its observations.
  /// </summary>
  public static IReadOnlyList<CheckTimingRow> Of(BuiltFlow flow)
  {
    ArgumentNullException.ThrowIfNull(flow);
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );
    var items = flow.Steps.SelectMany(s => s.Inputs.Concat(s.Outputs)).ToList();
    var rows = new List<CheckTimingRow>(ResourceRows(items));
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var item in items)
    {
      // An item that declares only built-ins has rows too (ADR 0012, opt-in).
      if (item is not ICheckedItem checkedItem || !seen.Add(item.Label))
        continue;
      rows.AddRange(checkedItem.ResolveTimings(written.Contains(item.Label)));
    }
    return rows;
  }

  private static IEnumerable<CheckTimingRow> ResourceRows(IEnumerable<IItem> items) =>
    items
      .OfType<IHasResourceChecks>()
      .SelectMany(i => i.ResourceChecks)
      .GroupBy(c => (c.Resource, c.Label))
      .Select(g => g.First())
      .Select(c => new CheckTimingRow(
        c.Resource.DisplayName,
        c.Label,
        CheckKind.Value,
        c.At,
        new ItemRole.Unwritten(),
        ResourceCheck.Possible,
        new ResolvedTimings(c.ResolvedAt, CheckAt.Auto)
      )
      {
        Entry = CheckMatrixEntry.ResourceCheck,
      });

  /// <summary>
  /// Render <paramref name="rows"/> as a text table: one line per check or
  /// observation (marked <c>◆</c>), one column per timing, grouped by
  /// resource, then by item.
  /// </summary>
  public static string Render(IReadOnlyList<CheckTimingRow> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    var text = new StringBuilder();
    text.Append("Columns: ")
      .AppendJoin(", ", Columns.Select(c => $"{c.Code} = {c.Name}"))
      .Append('\n');
    text.Append("Cells: ● runs, ○ possible but not selected, - can't happen, ")
      .Append("! asked for but can't happen\n");
    text.Append("Rows: ◆ an observation (a value, never a gate)\n\n");
    if (rows.Count == 0)
      return text.Append("No item in the flows declares checks or observations.\n").ToString();

    var width = Math.Max(
      rows.Max(r => Label(r).Length + 2),
      rows.Max(r => r.ItemLabel.Length + Describe(r).Length + 3)
    );
    text.Append(new string(' ', width + 2))
      .AppendJoin(" ", Columns.Select(c => c.Code))
      .Append('\n');
    var groups = rows.GroupBy(r =>
      (r.ItemLabel, Resource: r.Entry == CheckMatrixEntry.ResourceCheck)
    );
    foreach (var group in groups)
    {
      text.Append($"{group.Key.ItemLabel} ({Describe(group.First())})\n");
      foreach (var row in group)
      {
        text.Append("  ").Append(Label(row).PadRight(width)).Append(' ');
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

  private static string Label(CheckTimingRow row) =>
    row.Entry == CheckMatrixEntry.Observation ? $"◆ {row.CheckLabel}" : row.CheckLabel;

  private static string Describe(CheckTimingRow row) =>
    row.Entry == CheckMatrixEntry.ResourceCheck ? "shared resource" : Describe(row.Role);

  private static string Describe(ItemRole role) =>
    role switch
    {
      ItemRole.Configuration => "configuration",
      ItemRole.Unwritten => "not written by the flows",
      ItemRole.Written => "written by the flows",
      ItemRole.Memory => "in memory",
    };
}
