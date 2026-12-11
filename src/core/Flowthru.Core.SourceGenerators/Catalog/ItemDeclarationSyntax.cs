using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Reads a catalog item's declaration from its property's syntax: the
/// <c>Declare(Item.Of&lt;T&gt;(…)…)</c> chain, and the capability opt-ins and
/// use restrictions it calls. Generators and analyzers judge the same
/// declaration the same way.
/// </summary>
/// <remarks>
/// <para>
/// The chain may be written inline or built by a helper in the same
/// compilation. Given the compilation and the property's symbol, the reader
/// follows a helper whose body is the anchor chain itself: an expression-bodied
/// method or property, or one whose body is a single <c>return</c>. It
/// follows a helper the chain starts with (<c>Declare(Raw("Orders").Bind(…))</c>),
/// a helper called on the anchor as an extension method
/// (<c>Item.Of&lt;T&gt;("Orders").Audited()</c>), and a parameter of a helper
/// back to the argument its caller passed. Helpers may call helpers, up to
/// <see cref="MaxHelperDepth"/> deep; a helper that reaches itself is not
/// followed.
/// </para>
/// <para>
/// Anything more dynamic isn't read: an anchor held in a local, a field or
/// an auto-property; a helper with statements before its <c>return</c>, or
/// with several; a helper overloaded so that the name and argument count
/// don't pick one; a virtual or abstract helper; a helper from another
/// assembly. Such a declaration is unknown (<c>null</c>), and what the
/// analyzers would have reported is left to pre-flight or run time. Helpers
/// are found by name in the symbol table, never through a semantic model of
/// another syntax tree.
/// </para>
/// </remarks>
internal static class ItemDeclarationSyntax
{
  /// <summary>The restriction that forbids writing the item.</summary>
  public const string ReadOnly = "ReadOnly";

  /// <summary>The restriction that forbids reading the item.</summary>
  public const string WriteOnly = "WriteOnly";

  /// <summary>How many helpers deep a chain is followed.</summary>
  public const int MaxHelperDepth = 8;

  /// <summary>The use restrictions a chain can call that the analyzers judge steps by.</summary>
  public static readonly ImmutableArray<string> Restrictions = ImmutableArray.Create(
    ReadOnly,
    WriteOnly
  );

  /// <summary>The opt-in methods, by the capability name each records.</summary>
  public static readonly ImmutableArray<string> OptIns = ImmutableArray.Create(
    "Streamable",
    "StreamingSink",
    "Staged",
    "ByteAddressable",
    "BulkExportable",
    "BulkImportable",
    "Persistent",
    "Transient"
  );

  /// <summary>
  /// <c>true</c> when <paramref name="property"/>'s getter is a
  /// <c>Declare(…)</c> call, whatever its argument. Syntax only, for a
  /// generator's predicate.
  /// </summary>
  public static bool CallsDeclare(PropertyDeclarationSyntax property) =>
    DeclareCall(property) is not null;

  /// <summary>
  /// The declaration on <paramref name="property"/>, written inline only: the
  /// <c>Item.Of</c> call that starts its chain and the opt-ins the chain
  /// calls, in chain order. <c>null</c> when the property doesn't declare its
  /// item inline.
  /// </summary>
  public static Declaration? Of(PropertyDeclarationSyntax property) =>
    Of(property, null, null, CancellationToken.None);

  /// <summary>
  /// The declaration on <paramref name="property"/>, following helpers in
  /// <paramref name="compilation"/> when it and <paramref name="symbol"/> (the
  /// property's symbol) are given. <c>null</c> when it can't be read.
  /// </summary>
  public static Declaration? Of(
    PropertyDeclarationSyntax property,
    IPropertySymbol? symbol,
    Compilation? compilation,
    CancellationToken cancellationToken
  )
  {
    if (DeclareCall(property) is not { } declare)
      return null;
    var reader = new Reader(compilation, cancellationToken);
    return reader.Read(declare.ArgumentList.Arguments[0].Expression, symbol?.ContainingType);
  }

  /// <summary>
  /// The chain below <paramref name="receiver"/>, read the same way as a
  /// declaration's: <c>null</c> when it doesn't reach <c>Item.Of</c>.
  /// <paramref name="owner"/> is the type whose members an unqualified helper
  /// name resolves against.
  /// </summary>
  public static Declaration? Below(
    ExpressionSyntax receiver,
    INamedTypeSymbol? owner,
    Compilation? compilation,
    CancellationToken cancellationToken
  ) => new Reader(compilation, cancellationToken).Read(receiver, owner);

  /// <summary>The property's getter expression when it is <c>Declare(x)</c>.</summary>
  private static InvocationExpressionSyntax? DeclareCall(PropertyDeclarationSyntax property)
  {
    var getter = property.AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.Text == "get");
    var body =
      property.ExpressionBody?.Expression
      ?? getter?.ExpressionBody?.Expression
      ?? getter?.Body?.Statements.OfType<ReturnStatementSyntax>().SingleOrDefault()?.Expression;
    return
      body is InvocationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } } declare
      && IsDeclare(declare.Expression)
      ? declare
      : null;
  }

  private static bool IsDeclare(ExpressionSyntax expression) =>
    expression switch
    {
      SimpleNameSyntax name => name.Identifier.Text == "Declare",
      MemberAccessExpressionSyntax
      {
        Expression: ThisExpressionSyntax or BaseExpressionSyntax,
        Name: var name,
      } => name.Identifier.Text == "Declare",
      _ => false,
    };

  private static bool IsItem(ExpressionSyntax expression) =>
    expression switch
    {
      IdentifierNameSyntax name => name.Identifier.Text == "Item",
      MemberAccessExpressionSyntax access => access.Name.Identifier.Text == "Item",
      AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text == "Item",
      _ => false,
    };

  /// <summary>
  /// Walks one chain, outermost call first, into the helpers it calls.
  /// </summary>
  private sealed class Reader(Compilation? compilation, CancellationToken cancellationToken)
  {
    private readonly List<string> _optIns = new();
    private readonly List<string> _restrictions = new();
    private readonly List<InvocationExpressionSyntax> _binds = new();
    private readonly HashSet<ISymbol> _following = new(SymbolEqualityComparer.Default);
    private bool _viaHelper;

    public Declaration? Read(ExpressionSyntax expression, INamedTypeSymbol? owner)
    {
      if (
        Walk(expression, new Frame(owner, ImmutableDictionary<string, Argument>.Empty, 0))
        is not { } of
      )
        return null;
      _optIns.Reverse();
      _binds.Reverse();
      var restrictions = new List<string>();
      for (var i = _restrictions.Count - 1; i >= 0; i--)
      {
        if (!restrictions.Contains(_restrictions[i]))
          restrictions.Add(_restrictions[i]);
      }
      return new Declaration(
        of,
        _optIns.ToImmutableArray(),
        restrictions.ToImmutableArray(),
        _binds.ToImmutableArray(),
        _viaHelper
      );
    }

    /// <summary>The <c>Item.Of</c> call the chain from <paramref name="expression"/> reaches.</summary>
    private InvocationExpressionSyntax? Walk(ExpressionSyntax expression, Frame frame)
    {
      var current = expression;
      while (true)
      {
        cancellationToken.ThrowIfCancellationRequested();
        while (current is ParenthesizedExpressionSyntax parenthesized)
          current = parenthesized.Expression;

        switch (current)
        {
          case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call:
          {
            var name = access.Name.Identifier.Text;
            if (name == "Of" && IsItem(access.Expression))
              return call;
            // A helper named on a type or on this (Anchors.Raw("x"), this.Raw("x")).
            if (
              access.Expression is not InvocationExpressionSyntax
              && Helper(frame, access.Expression, name, call.ArgumentList, invoked: true)
                is { } qualified
            )
              return Follow(qualified, call.ArgumentList, receiver: null, frame);
            // A helper called on the anchor as an extension method.
            if (Extension(name, call.ArgumentList) is { } extension)
              return Follow(extension, call.ArgumentList, receiver: access.Expression, frame);
            Record(name, call);
            current = access.Expression;
            continue;
          }
          case InvocationExpressionSyntax { Expression: SimpleNameSyntax simple } call:
            return
              Helper(frame, null, simple.Identifier.Text, call.ArgumentList, invoked: true)
                is { } helper
              ? Follow(helper, call.ArgumentList, receiver: null, frame)
              : null;
          case IdentifierNameSyntax identifier:
            if (frame.Arguments.TryGetValue(identifier.Identifier.Text, out var argument))
            {
              current = argument.Expression;
              frame = argument.Frame;
              continue;
            }
            return
              Helper(frame, null, identifier.Identifier.Text, null, invoked: false) is { } property
              ? Follow(property, null, receiver: null, frame)
              : null;
          case MemberAccessExpressionSyntax access:
            return
              Helper(frame, access.Expression, access.Name.Identifier.Text, null, invoked: false)
                is { } qualifiedProperty
              ? Follow(qualifiedProperty, null, receiver: null, frame)
              : null;
          default:
            return null;
        }
      }
    }

    private void Record(string name, InvocationExpressionSyntax call)
    {
      if (OptIns.Contains(name))
        _optIns.Add(name);
      if (Restrictions.Contains(name) && call.ArgumentList.Arguments.Count == 0)
        _restrictions.Add(name);
      if (name == "Bind")
        _binds.Add(call);
    }

    /// <summary>
    /// Continue the walk in <paramref name="helper"/>'s body, its parameters
    /// standing for the arguments of the call that reached it.
    /// </summary>
    private InvocationExpressionSyntax? Follow(
      HelperBody helper,
      ArgumentListSyntax? arguments,
      ExpressionSyntax? receiver,
      Frame caller
    )
    {
      if (caller.Depth >= MaxHelperDepth || !_following.Add(helper.Symbol))
        return null;
      var bound = ImmutableDictionary.CreateBuilder<string, Argument>();
      var parameters = helper.Parameters;
      var offset = 0;
      if (receiver is not null && parameters.Length > 0)
      {
        bound[parameters[0].Name] = new Argument(receiver, caller);
        offset = 1;
      }
      if (arguments is not null)
      {
        for (var i = 0; i < arguments.Arguments.Count; i++)
        {
          var argument = arguments.Arguments[i];
          var name =
            argument.NameColon?.Name.Identifier.Text
            ?? (i + offset < parameters.Length ? parameters[i + offset].Name : null);
          if (name is not null)
            bound[name] = new Argument(argument.Expression, caller);
        }
      }
      _viaHelper = true;
      var reached = Walk(
        helper.Body,
        new Frame(helper.Symbol.ContainingType, bound.ToImmutable(), caller.Depth + 1)
      );
      _following.Remove(helper.Symbol);
      return reached;
    }

    /// <summary>
    /// The helper a name resolves to: a member of <paramref name="receiver"/>
    /// when it names a type, or of the frame's type (its bases and the types
    /// it nests in) when it is absent, <c>this</c> or <c>base</c>.
    /// </summary>
    private HelperBody? Helper(
      Frame frame,
      ExpressionSyntax? receiver,
      string name,
      ArgumentListSyntax? arguments,
      bool invoked
    )
    {
      if (compilation is null)
        return null;
      IEnumerable<INamedTypeSymbol> types;
      if (receiver is null or ThisExpressionSyntax or BaseExpressionSyntax)
      {
        types = Scope(frame.Owner);
      }
      else if (TypeName(receiver) is { } typeName)
      {
        types = compilation
          .GetSymbolsWithName(typeName, SymbolFilter.Type, cancellationToken)
          .OfType<INamedTypeSymbol>();
      }
      else
        return null;

      var candidates = types
        .SelectMany(t => t.GetMembers(name))
        .Where(m => invoked ? m is IMethodSymbol : m is IPropertySymbol)
        .Where(m => !invoked || Fits((IMethodSymbol)m, arguments, extension: false))
        .Distinct(SymbolEqualityComparer.Default)
        .ToList();
      return candidates.Count == 1 ? Body(candidates[0]) : null;
    }

    /// <summary>
    /// The extension-method helper <paramref name="name"/> names, when
    /// exactly one source extension method of that name returns an anchor
    /// and fits the call.
    /// </summary>
    private HelperBody? Extension(string name, ArgumentListSyntax arguments)
    {
      if (
        compilation is null
        || OptIns.Contains(name)
        || Restrictions.Contains(name)
        || name == "Bind"
      )
        return null;
      var candidates = compilation
        .GetSymbolsWithName(name, SymbolFilter.Member, cancellationToken)
        .OfType<IMethodSymbol>()
        .Where(m => m.IsExtensionMethod && Fits(m, arguments, extension: true))
        .ToList();
      return candidates.Count == 1 ? Body(candidates[0]) : null;
    }

    private static bool Fits(IMethodSymbol method, ArgumentListSyntax? arguments, bool extension)
    {
      var count = arguments?.Arguments.Count ?? 0;
      var parameters = extension ? method.Parameters.Skip(1).ToList() : method.Parameters.ToList();
      var required = parameters.Count(p => !p.IsOptional && !p.IsParams);
      return count >= required
        && (count <= parameters.Count || parameters.LastOrDefault()?.IsParams == true);
    }

    /// <summary>The helper's anchor chain, when it is a helper this reader follows.</summary>
    private HelperBody? Body(ISymbol symbol)
    {
      if (symbol.IsAbstract || symbol.IsVirtual || symbol.IsOverride || symbol.IsExtern)
        return null;
      var returned = symbol switch
      {
        IMethodSymbol method => method.ReturnType,
        IPropertySymbol property => property.Type,
        _ => null,
      };
      if (!ItemAnchorSymbols.IsAnchor(returned) || symbol.DeclaringSyntaxReferences.Length != 1)
        return null;
      var syntax = symbol.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
      var body = syntax switch
      {
        MethodDeclarationSyntax method => method.ExpressionBody?.Expression
          ?? SingleReturn(method.Body),
        PropertyDeclarationSyntax property => property.ExpressionBody?.Expression
          ?? Getter(property),
        _ => null,
      };
      if (body is null)
        return null;
      var parameters = symbol is IMethodSymbol m
        ? m.Parameters
        : ImmutableArray<IParameterSymbol>.Empty;
      return new HelperBody(symbol, body, parameters);
    }

    private static ExpressionSyntax? Getter(PropertyDeclarationSyntax property)
    {
      var getter = property.AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.Text == "get");
      return getter?.ExpressionBody?.Expression ?? SingleReturn(getter?.Body);
    }

    private static ExpressionSyntax? SingleReturn(BlockSyntax? block) =>
      block is { Statements: { Count: 1 } statements }
      && statements[0] is ReturnStatementSyntax { Expression: { } returned }
        ? returned
        : null;

    private static IEnumerable<INamedTypeSymbol> Scope(INamedTypeSymbol? owner)
    {
      for (var outer = owner; outer is not null; outer = outer.ContainingType)
      {
        for (var type = outer; type is not null; type = type.BaseType)
          yield return type;
      }
    }

    private static string? TypeName(ExpressionSyntax receiver) =>
      receiver switch
      {
        IdentifierNameSyntax identifier => identifier.Identifier.Text,
        GenericNameSyntax generic => generic.Identifier.Text,
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
        _ => null,
      };
  }

  private sealed record Frame(
    INamedTypeSymbol? Owner,
    ImmutableDictionary<string, Argument> Arguments,
    int Depth
  );

  private sealed record Argument(ExpressionSyntax Expression, Frame Frame);

  private sealed record HelperBody(
    ISymbol Symbol,
    ExpressionSyntax Body,
    ImmutableArray<IParameterSymbol> Parameters
  );

  /// <summary>An item declaration read from syntax.</summary>
  /// <param name="Of">The <c>Item.Of&lt;T&gt;(label)</c> call that starts the chain.</param>
  /// <param name="OptIns">The capability opt-ins the chain calls, in chain order.</param>
  /// <param name="Restrictions">
  /// The use restrictions (<c>ReadOnly</c>, <c>WriteOnly</c>) the chain calls, in chain order.
  /// </param>
  /// <param name="Binds">The <c>.Bind(…)</c> calls the chain makes, in chain order.</param>
  /// <param name="ViaHelper">
  /// <c>true</c> when the chain was read through at least one helper, so
  /// <paramref name="Of"/> may be in another member, shared by other items.
  /// </param>
  public sealed record Declaration(
    InvocationExpressionSyntax Of,
    ImmutableArray<string> OptIns,
    ImmutableArray<string> Restrictions,
    ImmutableArray<InvocationExpressionSyntax> Binds,
    bool ViaHelper
  );
}
