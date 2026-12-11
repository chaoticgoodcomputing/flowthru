using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Flowthru.Core.SourceGenerators.Schema.Column;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// The doc-comment half of <see cref="CatalogPropertyGenerator"/>. Lifts each
/// documented catalog property's <c>&lt;summary&gt;</c> (the item's
/// description) and custom XML doc elements (its custom properties) and
/// emits a module initializer that registers them with
/// <c>Flowthru.Data.Catalog.CatalogItemMetadata</c>.
/// </summary>
/// <remarks>
/// Doc comments are read from the property's leading trivia, not from
/// <see cref="ISymbol.GetDocumentationCommentXml"/>: projects that don't set
/// <c>GenerateDocumentationFile</c> compile with documentation parsing off,
/// and the symbol API returns nothing there.
/// </remarks>
internal static class CatalogItemDocumentation
{
  private const string CatalogAbstractFullName = "Flowthru.Data.Catalog.CatalogAbstract";
  private const string IItemFullName = "Flowthru.Data.Catalog.IItem";

  /// <summary>Standard C# doc tags; every other top-level element is custom metadata.</summary>
  private static readonly HashSet<string> StandardTags =
    new(StringComparer.Ordinal)
    {
      "summary",
      "remarks",
      "example",
      "param",
      "typeparam",
      "returns",
      "value",
      "exception",
      "seealso",
      "see",
      "inheritdoc",
      "include",
      "permission",
      "para",
      "list",
      "code",
      "c",
      "paramref",
      "typeparamref",
      "note",
    };

  private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

  // Runs on every property in the compilation, so it checks trivia kinds
  // rather than building the trivia's text. With documentation mode off,
  // "///" parses as an ordinary single-line comment.
  public static bool HasDocComment(SyntaxNode node) =>
    node is PropertyDeclarationSyntax property && property.GetLeadingTrivia().Any(IsDocComment);

  private static bool IsDocComment(SyntaxTrivia trivia) =>
    trivia.Kind() switch
    {
      SyntaxKind.SingleLineDocumentationCommentTrivia => true,
      SyntaxKind.SingleLineCommentTrivia => trivia
        .ToString()
        .StartsWith("///", StringComparison.Ordinal),
      _ => false,
    };

  public static CatalogItemDocInfo? Extract(GeneratorSyntaxContext ctx, CancellationToken ct)
  {
    var declaration = (PropertyDeclarationSyntax)ctx.Node;
    if (ctx.SemanticModel.GetDeclaredSymbol(declaration, ct) is not IPropertySymbol property)
    {
      return null;
    }
    var catalog = property.ContainingType;
    if (
      catalog is null
      || catalog.IsGenericType
      || !DerivesFrom(catalog, CatalogAbstractFullName)
      || !IsItem(property.Type)
      || !ctx.SemanticModel.Compilation.IsSymbolAccessibleWithin(
        catalog,
        ctx.SemanticModel.Compilation.Assembly
      )
    )
    {
      return null;
    }

    var (doc, malformed) = ParseDocComment(declaration);
    if (malformed is not null)
    {
      return new CatalogItemDocInfo(
        CatalogTypeFqn: catalog.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        CatalogNamespace: "",
        CatalogMetadataName: "",
        PropertyName: property.Name,
        Description: null,
        CustomProperties: ImmutableArray<KeyValuePair<string, string>>.Empty
      )
      {
        Malformed = malformed,
        Location = LocationInfo.From(declaration.Identifier.GetLocation()),
      };
    }
    if (doc is null)
    {
      return null;
    }

    var summary = doc.Element("summary");
    var description = summary is null ? null : NormalizedText(summary);
    var custom = doc.Elements()
      .Where(e => !StandardTags.Contains(e.Name.LocalName))
      .GroupBy(e => e.Name.LocalName, StringComparer.Ordinal)
      .Select(g => new KeyValuePair<string, string>(g.Key, NormalizedText(g.First())))
      .ToImmutableArray();

    if (string.IsNullOrEmpty(description) && custom.IsEmpty)
    {
      return null;
    }

    return new CatalogItemDocInfo(
      CatalogTypeFqn: catalog.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
      CatalogNamespace: catalog.ContainingNamespace.IsGlobalNamespace
        ? ""
        : catalog.ContainingNamespace.ToDisplayString(),
      CatalogMetadataName: catalog.ToDisplayString().Replace('.', '_').Replace('+', '_'),
      PropertyName: property.Name,
      Description: string.IsNullOrEmpty(description) ? null : description,
      CustomProperties: custom
    );
  }

  public static void Emit(SourceProductionContext ctx, ImmutableArray<CatalogItemDocInfo> items)
  {
    if (items.IsDefaultOrEmpty)
    {
      return;
    }

    foreach (var malformed in items.Where(i => i.Malformed is not null))
    {
      ctx.ReportDiagnostic(
        Diagnostic.Create(
          CatalogDiagnostics.MalformedItemDocComment,
          malformed.Location?.ToLocation(),
          malformed.PropertyName,
          malformed.Malformed
        )
      );
    }

    foreach (
      var group in items
        .Where(i => i.Malformed is null)
        .GroupBy(i => (i.CatalogTypeFqn, i.CatalogNamespace, i.CatalogMetadataName))
    )
    {
      var (typeFqn, ns, metadataName) = group.Key;
      var sb = new StringBuilder();
      sb.AppendLine("// <auto-generated/>");
      sb.AppendLine("#nullable enable");
      sb.AppendLine(
        "#pragma warning disable CA2255 // ModuleInitializer in a library is the registration point"
      );
      sb.AppendLine();
      if (!string.IsNullOrEmpty(ns))
      {
        sb.AppendLine($"namespace {ns};");
        sb.AppendLine();
      }
      sb.AppendLine(
        $"internal static class FlowthruItemMetadata_{SanitizeIdentifier(metadataName)}"
      );
      sb.AppendLine("{");
      sb.AppendLine("  [global::System.Runtime.CompilerServices.ModuleInitializer]");
      sb.AppendLine("  internal static void Register()");
      sb.AppendLine("  {");

      // Partial properties declare twice; the first documented declaration wins.
      foreach (var item in group.GroupBy(i => i.PropertyName).Select(g => g.First()))
      {
        var description = item.Description is null ? "null" : Literal(item.Description);
        sb.AppendLine("    global::Flowthru.Data.Catalog.CatalogItemMetadata.Register(");
        sb.AppendLine($"      typeof({typeFqn}),");
        sb.AppendLine($"      {Literal(item.PropertyName)},");
        sb.AppendLine($"      {description},");
        sb.AppendLine("      new global::System.Collections.Generic.Dictionary<string, string>");
        sb.AppendLine("      {");
        foreach (var pair in item.CustomProperties)
        {
          sb.AppendLine($"        [{Literal(pair.Key)}] = {Literal(pair.Value)},");
        }
        sb.AppendLine("      }");
        sb.AppendLine("    );");
      }

      sb.AppendLine("  }");
      sb.AppendLine("}");

      ctx.AddSource(
        $"{metadataName}.ItemMetadata.g.cs",
        SourceText.From(sb.ToString(), Encoding.UTF8)
      );
    }
  }

  /// <summary>
  /// The property's doc comment as XML; or, when it isn't well-formed, why
  /// not; or neither when it has none.
  /// </summary>
  private static (XElement? Doc, string? Malformed) ParseDocComment(
    PropertyDeclarationSyntax declaration
  )
  {
    var lines = declaration
      .GetLeadingTrivia()
      .ToFullString()
      .Split('\n')
      .Select(l => l.Trim())
      .Where(l => l.StartsWith("///", StringComparison.Ordinal))
      .Select(l => l.Substring(3))
      .ToList();
    if (lines.Count == 0)
    {
      return (null, null);
    }
    try
    {
      return (
        XElement.Parse(
          "<doc>" + string.Join("\n", lines) + "</doc>",
          LoadOptions.PreserveWhitespace
        ),
        null
      );
    }
    catch (XmlException ex)
    {
      return (null, ex.Message);
    }
  }

  /// <summary>
  /// The element's text with references rendered as their target name
  /// (<c>&lt;see cref="T:Ns.Config"/&gt;</c> → <c>Config</c>) and whitespace
  /// collapsed.
  /// </summary>
  private static string NormalizedText(XElement element)
  {
    var sb = new StringBuilder();
    AppendText(element, sb);
    return Whitespace.Replace(sb.ToString(), " ").Trim();
  }

  private static void AppendText(XElement element, StringBuilder sb)
  {
    foreach (var node in element.Nodes())
    {
      switch (node)
      {
        case XText text:
          sb.Append(text.Value);
          break;
        case XElement child when child.IsEmpty:
          sb.Append(ReferenceName(child));
          break;
        case XElement child:
          AppendText(child, sb);
          break;
      }
    }
  }

  private static string ReferenceName(XElement element)
  {
    var target =
      (string?)element.Attribute("cref")
      ?? (string?)element.Attribute("langword")
      ?? (string?)element.Attribute("name")
      ?? (string?)element.Attribute("href")
      ?? "";
    // cref="T:Ns.Type" or cref="Ns.Type.Member" → the last segment.
    var colon = target.IndexOf(':');
    if (colon >= 0 && colon < 2)
    {
      target = target.Substring(colon + 1);
    }
    if (element.Attribute("cref") is not null)
    {
      var paren = target.IndexOf('(');
      var head = paren >= 0 ? target.Substring(0, paren) : target;
      var dot = head.LastIndexOf('.');
      target = dot >= 0 ? head.Substring(dot + 1) : head;
    }
    return target;
  }

  private static bool DerivesFrom(INamedTypeSymbol type, string baseFullName)
  {
    for (var current = type.BaseType; current is not null; current = current.BaseType)
    {
      if (current.ToDisplayString() == baseFullName)
      {
        return true;
      }
    }
    return false;
  }

  private static bool IsItem(ITypeSymbol type) =>
    type.ToDisplayString() == IItemFullName
    || type.AllInterfaces.Any(i => i.ToDisplayString() == IItemFullName);

  private static string Literal(string value) =>
    "\""
    + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n")
    + "\"";

  private static string SanitizeIdentifier(string value)
  {
    var sb = new StringBuilder(value.Length);
    foreach (var ch in value)
    {
      sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
    }
    return sb.ToString();
  }
}

/// <summary>
/// Doc-comment metadata for one catalog property. Equality is by value,
/// including the custom properties, so incremental generation caches it.
/// </summary>
internal sealed record CatalogItemDocInfo(
  string CatalogTypeFqn,
  string CatalogNamespace,
  string CatalogMetadataName,
  string PropertyName,
  string? Description,
  ImmutableArray<KeyValuePair<string, string>> CustomProperties
)
{
  /// <summary>Why the doc comment isn't well-formed XML; <c>null</c> when it is.</summary>
  public string? Malformed { get; init; }

  /// <summary>Where to report <see cref="Malformed"/>: the property's name.</summary>
  public LocationInfo? Location { get; init; }

  public bool Equals(CatalogItemDocInfo? other) =>
    other is not null
    && CatalogTypeFqn == other.CatalogTypeFqn
    && CatalogNamespace == other.CatalogNamespace
    && CatalogMetadataName == other.CatalogMetadataName
    && PropertyName == other.PropertyName
    && Description == other.Description
    && Malformed == other.Malformed
    && Location == other.Location
    && CustomProperties.SequenceEqual(other.CustomProperties);

  public override int GetHashCode() => (CatalogTypeFqn, PropertyName, Description).GetHashCode();
}
