using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Adds and removes a method's attributes, one per line, keeping the
/// method's doc comment and indentation where they were.
/// </summary>
internal static class AttributeEdits
{
  /// <summary>
  /// <paramref name="method"/> without <paramref name="attribute"/>, and
  /// without its brackets when it was alone in them.
  /// </summary>
  public static MethodDeclarationSyntax Remove(
    MethodDeclarationSyntax method,
    AttributeSyntax attribute
  )
  {
    if (attribute.Parent is not AttributeListSyntax list)
      return method;
    if (list.Attributes.Count > 1)
      return method.RemoveNode(attribute, SyntaxRemoveOptions.KeepNoTrivia)!;

    var index = method.AttributeLists.IndexOf(list);
    var lists = method.AttributeLists.RemoveAt(index);
    var leading = list.GetLeadingTrivia();
    if (index > 0)
      return method.WithAttributeLists(lists);
    // The first list carries the method's doc comment and indentation.
    if (lists.Count > 0)
      return method.WithAttributeLists(
        lists.Replace(lists[0], lists[0].WithLeadingTrivia(leading))
      );
    return method.WithAttributeLists(lists).WithLeadingTrivia(leading);
  }

  /// <summary><paramref name="method"/> with <c>[<paramref name="name"/>]</c> on its own line, first.</summary>
  public static MethodDeclarationSyntax AddFirst(MethodDeclarationSyntax method, string name)
  {
    var leading = method.GetLeadingTrivia();
    var indentation = leading.Reverse().TakeWhile(t => !t.IsKind(SyntaxKind.EndOfLineTrivia));
    var list = SyntaxFactory
      .AttributeList(
        SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Attribute(SyntaxFactory.ParseName(name)))
      )
      // Elastic trivia would let the formatter re-indent the method.
      .NormalizeWhitespace()
      .WithLeadingTrivia(leading)
      .WithTrailingTrivia(SyntaxFactory.EndOfLine("\n"));
    var trimmed = method.WithLeadingTrivia(SyntaxFactory.TriviaList(indentation.Reverse()));
    return trimmed.WithAttributeLists(trimmed.AttributeLists.Insert(0, list));
  }
}
