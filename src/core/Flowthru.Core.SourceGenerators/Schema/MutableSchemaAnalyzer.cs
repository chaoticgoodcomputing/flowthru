using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Schema;

/// <summary>
/// Emits <c>FT1005</c> when a <c>[FlowthruSchema]</c> type's property has a
/// <c>set</c> accessor or a mutable collection type (<c>List&lt;T&gt;</c>,
/// arrays, dictionaries, sets, and the other mutable BCL collections,
/// including ones nested inside a read-only collection). ADR 0012: checks and
/// steps share loaded data, so a mutable schema would let a check, or a
/// downstream step, change what the others see.
/// </summary>
/// <remarks>
/// <c>byte[]</c> is exempt: it's a binary scalar column (Arrow <c>Binary</c>,
/// EF Core <c>bytea</c>), not a collection of items.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MutableSchemaAnalyzer : DiagnosticAnalyzer
{
  private const string AttributeFullName = "Flowthru.Data.Schema.FlowthruSchemaAttribute";

  /// <summary>
  /// Diagnostic property naming what the code fix should do: <see cref="KindSetter"/>
  /// or <see cref="KindCollection"/>.
  /// </summary>
  public const string KindProperty = "Kind";

  /// <summary><see cref="KindProperty"/> value for a <c>set</c> accessor.</summary>
  public const string KindSetter = "Setter";

  /// <summary><see cref="KindProperty"/> value for a mutable collection type.</summary>
  public const string KindCollection = "Collection";

  /// <summary>
  /// Diagnostic property naming the read-only replacement family for a
  /// mutable collection: <see cref="ReplacementList"/>,
  /// <see cref="ReplacementArray"/>, <see cref="ReplacementDictionary"/>, or
  /// absent when there's no mechanical replacement (sets).
  /// </summary>
  public const string ReplacementProperty = "Replacement";

  /// <summary>List-shaped: becomes <c>IReadOnlyList&lt;T&gt;</c>.</summary>
  public const string ReplacementList = "List";

  /// <summary>Single-rank array: becomes <c>ImmutableArray&lt;T&gt;</c> or <c>IReadOnlyList&lt;T&gt;</c>.</summary>
  public const string ReplacementArray = "Array";

  /// <summary>Dictionary-shaped: becomes <c>IReadOnlyDictionary&lt;K,V&gt;</c>.</summary>
  public const string ReplacementDictionary = "Dictionary";

  private static readonly Dictionary<string, string?> MutableCollections =
    new()
    {
      ["System.Collections.Generic.List<T>"] = ReplacementList,
      ["System.Collections.Generic.IList<T>"] = ReplacementList,
      ["System.Collections.Generic.ICollection<T>"] = ReplacementList,
      ["System.Collections.Generic.LinkedList<T>"] = ReplacementList,
      ["System.Collections.Generic.Queue<T>"] = ReplacementList,
      ["System.Collections.Generic.Stack<T>"] = ReplacementList,
      ["System.Collections.ObjectModel.Collection<T>"] = ReplacementList,
      ["System.Collections.ObjectModel.ObservableCollection<T>"] = ReplacementList,
      ["System.Collections.Concurrent.ConcurrentBag<T>"] = ReplacementList,
      ["System.Collections.Concurrent.ConcurrentQueue<T>"] = ReplacementList,
      ["System.Collections.Concurrent.ConcurrentStack<T>"] = ReplacementList,
      ["System.Collections.Generic.Dictionary<TKey, TValue>"] = ReplacementDictionary,
      ["System.Collections.Generic.IDictionary<TKey, TValue>"] = ReplacementDictionary,
      ["System.Collections.Generic.SortedDictionary<TKey, TValue>"] = ReplacementDictionary,
      ["System.Collections.Generic.SortedList<TKey, TValue>"] = ReplacementDictionary,
      ["System.Collections.Concurrent.ConcurrentDictionary<TKey, TValue>"] = ReplacementDictionary,
      // Sets have no mechanical replacement: IReadOnlySet<T> is itself flagged
      // by FT2010 (set types can lose System.Text.Json's converter race).
      ["System.Collections.Generic.HashSet<T>"] = null,
      ["System.Collections.Generic.SortedSet<T>"] = null,
      ["System.Collections.Generic.ISet<T>"] = null,
    };

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(SchemaGeneratorDiagnostics.MutableSchema);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
  }

  private static void AnalyzeType(SymbolAnalysisContext context)
  {
    var type = (INamedTypeSymbol)context.Symbol;
    if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeFullName))
      return;

    foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
    {
      if (property.DeclaredAccessibility != Accessibility.Public || property.IsStatic)
        continue;

      ReportMutableCollections(context, type, property);

      if (
        property.IsImplicitlyDeclared || property.SetMethod is not { IsInitOnly: false } setMethod
      )
        continue;

      var setter = setMethod
        .DeclaringSyntaxReferences.FirstOrDefault()
        ?.GetSyntax(context.CancellationToken);
      context.ReportDiagnostic(
        Diagnostic.Create(
          SchemaGeneratorDiagnostics.MutableSchema,
          setter is AccessorDeclarationSyntax accessor
            ? accessor.Keyword.GetLocation()
            : property.Locations.FirstOrDefault() ?? Location.None,
          ImmutableDictionary<string, string?>.Empty.Add(KindProperty, KindSetter),
          type.Name,
          property.Name,
          "has a set accessor",
          "Use init"
        )
      );
    }
  }

  private static void ReportMutableCollections(
    SymbolAnalysisContext context,
    INamedTypeSymbol type,
    IPropertySymbol property
  )
  {
    var declaredType = property
      .DeclaringSyntaxReferences.Select(r => r.GetSyntax(context.CancellationToken))
      .Select(node =>
        node switch
        {
          PropertyDeclarationSyntax p => p.Type,
          ParameterSyntax p => p.Type,
          _ => null,
        }
      )
      .FirstOrDefault(t => t is not null);
    if (declaredType is null)
      return;

    foreach (var (symbol, syntax) in FindMutableCollections(property.Type, declaredType))
    {
      MutableCollections.TryGetValue(
        symbol is INamedTypeSymbol named ? named.OriginalDefinition.ToDisplayString() : "",
        out var replacement
      );
      if (symbol is IArrayTypeSymbol { Rank: 1 })
        replacement = ReplacementArray;

      var properties = ImmutableDictionary<string, string?>.Empty.Add(KindProperty, KindCollection);
      if (replacement is not null)
        properties = properties.Add(ReplacementProperty, replacement);

      context.ReportDiagnostic(
        Diagnostic.Create(
          SchemaGeneratorDiagnostics.MutableSchema,
          syntax.GetLocation(),
          properties,
          type.Name,
          property.Name,
          $"uses the mutable collection type '{symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'",
          replacement switch
          {
            ReplacementList => "Use IReadOnlyList<T>",
            ReplacementArray => "Use ImmutableArray<T> or IReadOnlyList<T>",
            ReplacementDictionary => "Use IReadOnlyDictionary<TKey, TValue>",
            _ => "Use a read-only collection such as IReadOnlyList<T>",
          }
        )
      );
    }
  }

  /// <summary>
  /// Walks the property's type symbol and its declared syntax in step, yielding
  /// each mutable collection with the syntax that spells it. Where the syntax
  /// doesn't line up with the symbol (an alias, say), the outermost syntax
  /// node stands in for anything found beneath it.
  /// </summary>
  private static IEnumerable<(ITypeSymbol Symbol, TypeSyntax Syntax)> FindMutableCollections(
    ITypeSymbol symbol,
    TypeSyntax syntax
  )
  {
    if (syntax is NullableTypeSyntax nullableSyntax)
    {
      syntax = nullableSyntax.ElementType;
      if (
        symbol is INamedTypeSymbol
        {
          OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
        } nullable
      )
        symbol = nullable.TypeArguments[0];
    }

    if (symbol is IArrayTypeSymbol array)
    {
      if (array.Rank == 1 && array.ElementType.SpecialType == SpecialType.System_Byte)
        yield break;
      yield return (symbol, syntax);
      yield break;
    }

    if (symbol is not INamedTypeSymbol { IsGenericType: true } named)
      yield break;

    if (MutableCollections.ContainsKey(named.OriginalDefinition.ToDisplayString()))
    {
      yield return (symbol, syntax);
      yield break;
    }

    var argumentSyntax = GenericArguments(syntax);
    for (var i = 0; i < named.TypeArguments.Length; i++)
    {
      var childSyntax =
        argumentSyntax is { } args && args.Count == named.TypeArguments.Length ? args[i] : syntax;
      foreach (var found in FindMutableCollections(named.TypeArguments[i], childSyntax))
        yield return found;
    }
  }

  private static SeparatedSyntaxList<TypeSyntax>? GenericArguments(TypeSyntax syntax) =>
    syntax switch
    {
      GenericNameSyntax g => g.TypeArgumentList.Arguments,
      QualifiedNameSyntax { Right: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      _ => null,
    };
}
