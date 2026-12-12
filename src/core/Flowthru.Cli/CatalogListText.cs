using System.Text;
using Flowthru.Data.Catalog;

namespace Flowthru.Cli;

/// <summary>
/// The text of <c>flowthru catalog list</c>: each catalog, then each of its
/// items with its type, description, effective binding (values set by
/// configuration name their key), constraints, opt-ins and custom metadata.
/// </summary>
/// <example>
/// <code>
/// Catalog 'Catalog', environment Production (2 items)
///
///   Companies: IEnumerable&lt;CompanySchema&gt;
///     Raw company records.
///     binding      csv on local
///       Root  Data = /srv/data  (← Flowthru:Roots:Data)
///       Path  raw/companies.csv  ← Flowthru:Catalog:Companies:Path
///     constraints  read-only
///     metadata     grain = one row per company
///
///   Warehouse: IEnumerable&lt;Order&gt;
///     binding      efcore using IDbContextFactory&lt;ShopDb&gt;
///       Password   [redacted]
/// </code>
/// </example>
internal static class CatalogListText
{
  private const int Column = 13;

  /// <param name="catalogs">The registered catalogs (<see cref="CatalogInspector.List"/>).</param>
  /// <param name="unknownLabels">
  /// Configured <c>Flowthru:Catalog</c> sections whose label names no item
  /// (<see cref="CatalogInspector.UnknownLabels"/>), listed last.
  /// </param>
  public static string Render(
    IReadOnlyList<CatalogListing> catalogs,
    IReadOnlyList<Flowthru.Validation.PreFlight.PreFlightError> unknownLabels
  )
  {
    var text = new StringBuilder();
    if (catalogs.Count == 0)
      text.AppendLine("No catalog is registered. Register one with RegisterCatalog<TCatalog>().");
    for (var i = 0; i < catalogs.Count; i++)
    {
      if (i > 0)
        text.AppendLine();
      Catalog(text, catalogs[i]);
    }
    if (unknownLabels.Count > 0)
    {
      text.AppendLine();
      foreach (var unknown in unknownLabels)
        text.AppendLine($"⚠ {unknown.Message}");
    }
    return text.ToString();
  }

  private static void Catalog(StringBuilder text, CatalogListing catalog)
  {
    var environment = catalog.Environment is { } env ? $", environment {env}" : "";
    if (catalog.Problem is { } problem)
    {
      text.AppendLine($"Catalog '{catalog.Label}'{environment}");
      text.AppendLine($"  ✗ couldn't be resolved: {problem}");
      return;
    }
    var count = catalog.Items.Count == 1 ? "1 item" : $"{catalog.Items.Count} items";
    text.AppendLine($"Catalog '{catalog.Label}'{environment} ({count})");
    foreach (var item in catalog.Items)
    {
      text.AppendLine();
      Item(text, item);
    }
  }

  private static void Item(StringBuilder text, ItemListing item)
  {
    text.AppendLine($"  {item.Label}: {item.TypeName}");
    if (item.Metadata.Description is { } description)
      text.AppendLine($"    {OneLine(description)}");
    if (item.HoldsState is { } state)
      Field(text, "holds", $"Flowthru's {state}");
    if (item.Problem is { } problem)
    {
      text.AppendLine($"    ✗ couldn't be bound: {OneLine(problem)}");
      return;
    }
    if (item.Binding is { } binding)
      Binding(text, binding, "binding", indent: 4);
    if (Constraints(item.Constraints) is { Length: > 0 } constraints)
      Field(text, "constraints", constraints);
    if (Declared(item) is { Length: > 0 } declared)
      Field(text, "declared", declared);
    if (item.Staging is { } staging)
    {
      if (staging.Binding is { } stagingBinding)
        Binding(text, stagingBinding, "staging", indent: 4, $"{staging.Label}, ");
      else
        Field(text, "staging", staging.Label);
    }
    var custom = item
      .Metadata.CustomProperties.OrderBy(p => p.Key, StringComparer.Ordinal)
      .ToList();
    for (var i = 0; i < custom.Count; i++)
      Field(text, i == 0 ? "metadata" : "", $"{custom[i].Key} = {OneLine(custom[i].Value)}");
    var definitions = item.Metadata.Fields.Where(f => f.Definition is not null).ToList();
    for (var i = 0; i < definitions.Count; i++)
      Field(
        text,
        i == 0 ? "definitions" : "",
        $"{definitions[i].Name} = {definitions[i].Definition}"
      );
  }

  private static void Binding(
    StringBuilder text,
    BindingListing binding,
    string name,
    int indent,
    string prefix = ""
  )
  {
    var shape = binding.Medium is { } medium ? $"{binding.Format} on {medium}" : binding.Format;
    if (binding.Services.Count > 0)
      shape += $" using {string.Join(", ", binding.Services)}";
    if (binding.Implicit)
      shape += " (no .Bind: kept in memory for the run)";
    Field(text, name, prefix + shape);
    var pad = new string(' ', indent + 2);
    var width = binding.Values.Count == 0 ? 0 : binding.Values.Max(v => v.Key.Length);
    foreach (var value in binding.Values)
    {
      var source = value.ConfigurationKey is { } key ? $"  ← {key}" : "";
      text.AppendLine($"{pad}{value.Key.PadRight(width)}  {Shown(binding, value)}{source}");
    }
    var accepted =
      binding.AcceptedKeys.Count == 0
        ? "reads no configuration keys"
        : $"reads {string.Join(", ", binding.AcceptedKeys)}";
    foreach (var ignored in binding.IgnoredConfigurationKeys)
      text.AppendLine($"{pad}⚠ {ignored} reaches nothing: the binding {accepted}");
  }

  // A local binding's root shows the directory it resolved to, and the
  // configuration key that set the directory, if one did.
  private static string Shown(BindingListing binding, BindingValueListing value) =>
    binding.Root is { } root
    && string.Equals(value.Key, LocalMedium.RootKey, StringComparison.OrdinalIgnoreCase)
      ? $"{root.Name} = {root.Directory}" + (root.ConfigurationKey is { } key ? $"  (← {key})" : "")
      : value.Value;

  private static void Field(StringBuilder text, string name, string value) =>
    text.AppendLine($"    {name.PadRight(Column)}{value}");

  private static string Constraints(ItemConstraints constraints)
  {
    var parts = new List<string>();
    if (constraints.ReadOnly)
      parts.Add("read-only");
    if (constraints.WriteOnly)
      parts.Add("write-only");
    if (constraints.MaxWriters is { } writers)
      parts.Add(writers == 1 ? "at most 1 writer" : $"at most {writers} writers");
    if (constraints.MaxReaders is { } readers)
      parts.Add(readers == 1 ? "at most 1 reader" : $"at most {readers} readers");
    return string.Join(", ", parts);
  }

  // The opt-ins, lowercased: persistent, transient, streamable, staged, …
  private static string Declared(ItemListing item)
  {
    var parts = item.Capabilities.Select(c => c.ToLowerInvariant()).ToList();
    if (item.Transient && !parts.Contains("transient"))
      parts.Add("transient");
    if (item.Staging is not null && !parts.Contains("staged"))
      parts.Add("staged");
    return string.Join(", ", parts.Distinct());
  }

  private static string OneLine(string text) =>
    string.Join(
      ' ',
      text.Split((char[])['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries)
    );
}
