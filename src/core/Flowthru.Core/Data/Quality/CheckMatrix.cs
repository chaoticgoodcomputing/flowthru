using System.Text;
using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Data.Quality;

/// <summary>What a row of the checks × timings matrix is about.</summary>
public enum CheckMatrixEntry
{
  /// <summary>A check declared on an item, built-ins included.</summary>
  Check = 0,

  /// <summary>An observation declared on an item: a value, never a gate.</summary>
  Observation = 1,

  /// <summary>
  /// A check a binding contributed on a shared resource, listed
  /// once per resource and label however many items contribute it.
  /// </summary>
  ResourceCheck = 2,
}

/// <summary>
/// One row of the checks × timings matrix: a declared check,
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

  /// <summary>
  /// How the flows touch the item's stored data. When a step reads it
  /// through a view (<c>.AsStream()</c>), the view's path; otherwise
  /// <see cref="AccessPath.InMemory"/>.
  /// </summary>
  public AccessPath Path { get; init; } = new AccessPath.InMemory();

  /// <summary>
  /// How each timing the check runs at, or asked for, is honored on
  /// <see cref="Path"/> (<see cref="CheckHonoring"/>). Empty for rows on
  /// <see cref="AccessPath.InMemory"/>, where every step-time check is inline.
  /// </summary>
  public IReadOnlyList<TimingHonoring> Honorings { get; init; } = [];
}

/// <summary>How a check at one timing is carried out on its row's access path.</summary>
/// <param name="Timing">One timing.</param>
/// <param name="Honoring">How it's carried out, or why it can't be.</param>
public sealed record TimingHonoring(CheckAt Timing, Honoring Honoring);

/// <summary>
/// The resolved checks × timings matrix of a flow. It differs per
/// environment, because binding traits do, so it's shown
/// (<c>flowthru catalog checks --env &lt;name&gt;</c>) rather than written in code.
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
    var views = ViewedReads(flow);
    var rows = new List<CheckTimingRow>(ResourceRows(items));
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var item in items)
    {
      // An item that declares only built-ins has rows too (opt-in).
      if (item.Checking.Declared is not { } checkedItem || !seen.Add(item.Label))
        continue;
      var resolved = checkedItem.ResolveTimings(written.Contains(item.Label));
      rows.AddRange(
        views.TryGetValue(item.Label, out var view)
          ? resolved.Select(r => Honor(r, view.Path, view.Staged))
          : resolved
      );
    }
    return rows;
  }

  /// <summary>
  /// The items the flows read or write through a view, by label: the view's
  /// access path, and whether the use stages. A read stages when every step
  /// reading it that way stages all its outputs; an in-place write stages
  /// when the item's binding stages the engine's write.
  /// </summary>
  private static Dictionary<string, (AccessPath Path, bool Staged)> ViewedReads(BuiltFlow flow) =>
    flow
      .Steps.SelectMany(ViewedUses)
      .GroupBy(u => u.Item.Label, StringComparer.Ordinal)
      .ToDictionary(
        g => g.Key,
        g => (g.First().Item.Checking.Path, g.All(u => u.Staged)),
        StringComparer.Ordinal
      );

  /// <summary>
  /// The uses <paramref name="step"/> makes through a view: its inputs read
  /// other than whole, and its outputs an engine writes in place.
  /// </summary>
  private static IEnumerable<(IItem Item, bool Staged)> ViewedUses(IStepNode step)
  {
    var outputsStaged = ReadingStep.AllStaged(step.Outputs);
    return step
      .Inputs.Where(i => i.Checking.Path is not AccessPath.InMemory)
      .Select(i => (i, outputsStaged))
      .Concat(
        step.Outputs.Where(o => o.Checking.Path is AccessPath.InPlace)
          .Select(o => (o, o is IStagesWrites { StagesWrites: true }))
      );
  }

  /// <summary>
  /// <paramref name="row"/> on <paramref name="path"/>: each of its timings'
  /// honoring, with a <c>BeforeRead</c> the path can't honor taken out of
  /// the timings it runs at. Asked for explicitly, it stays as a request the
  /// item can't honor (pre-flight fails with FT3015); left to <c>Auto</c>,
  /// it just narrows.
  /// </summary>
  internal static CheckTimingRow Honor(CheckTimingRow row, AccessPath path, bool staged)
  {
    if (row.Entry != CheckMatrixEntry.Check)
      return row with { Path = path };
    var honorings = Columns
      .Select(c => c.Timing)
      .Where(t => ((row.Resolved.At | row.Resolved.Unhonored) & t) != 0)
      .Select(t => new TimingHonoring(t, CheckHonoring.Resolve(row.Kind, t, path, staged)))
      .ToList();
    var unsupported = honorings
      .Where(h => h.Honoring is Honoring.Unsupported && (row.Resolved.At & h.Timing) != 0)
      .Aggregate(CheckTimings.None, (all, h) => all | h.Timing);
    return row with
    {
      Path = path,
      Honorings = honorings,
      Resolved = new ResolvedTimings(
        row.Resolved.At & ~unsupported,
        row.Resolved.Unhonored | (unsupported & row.Declared)
      ),
    };
  }

  /// <summary>
  /// The extra work and narrowing a step's views bring, one line each: every
  /// separate read, staged commit and unhonorable timing of a check on an
  /// item the step reads or writes through a view. What <c>--dry-run</c> lists.
  /// </summary>
  internal static IReadOnlyList<string> HonoringPlan(IStepNode step, Func<string, bool> written) =>
    ViewedUses(step)
      .Where(u => u.Item.Checking.Declared is not null)
      .SelectMany(u =>
        u.Item.Checking.Declared!.ResolveTimings(written(u.Item.Label))
          .Select(r => Honor(r, u.Item.Checking.Path, u.Staged))
          .SelectMany(r =>
            r.Honorings.Where(h =>
                h.Timing is CheckAt.BeforeRead or CheckAt.BeforeWrite or CheckAt.AfterWrite
                && h.Honoring is not Honoring.Inline
              )
              .Select(h =>
                $"{u.Item.Label} ({PathName(r.Path)}): '{r.CheckLabel}' at {h.Timing}: "
                + Describe(h.Honoring)
              )
          )
      )
      .ToList();

  private static string PathName(AccessPath path) =>
    path switch
    {
      AccessPath.InMemory => "whole",
      AccessPath.Streamed => "streamed",
      AccessPath.InPlace => "in place",
    };

  private static string Describe(Honoring honoring) =>
    honoring switch
    {
      Honoring.Inline => "inline",
      Honoring.SeparateRead => "a separate read",
      Honoring.Staged => "staged, settled before the outputs are published",
      Honoring.Unsupported u => $"not run ({u.Reason})",
    };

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
        new ResolvedTimings(c.ResolvedAt, CheckTimings.None)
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
      var first = group.First();
      var path = first.Path is AccessPath.InMemory ? "" : $"; read {PathName(first.Path)}";
      text.Append($"{group.Key.ItemLabel} ({Describe(first)}{path})\n");
      foreach (var row in group)
      {
        text.Append("  ").Append(Label(row).PadRight(width)).Append(' ');
        text.AppendJoin("  ", Columns.Select(c => Cell(row, c.Timing)));
        text.Append('\n');
      }
    }
    var notes = rows.SelectMany(r =>
        r.Honorings.Where(h => h.Honoring is not (Honoring.Inline or Honoring.SeparateRead))
          .Select(h => $"  {r.ItemLabel} · {r.CheckLabel}: {h.Timing} {Describe(h.Honoring)}")
      )
      .ToList();
    if (notes.Count > 0)
      text.Append("\nHow view reads honor checks:\n").AppendJoin('\n', notes).Append('\n');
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
