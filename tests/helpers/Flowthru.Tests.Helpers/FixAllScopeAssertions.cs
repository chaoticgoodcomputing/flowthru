using System.Reflection;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Flowthru.Tests.Helpers;

/// <summary>
/// Code migrations ship as <c>dotnet format analyzers --diagnostics FTxxxx</c>,
/// which applies only fixes whose Fix All provider supports
/// <see cref="FixAllScope.Solution"/>. These helpers find the fixes in an
/// assembly that don't.
/// </summary>
public static class FixAllScopeAssertions
{
  /// <summary>
  /// Every concrete <see cref="CodeFixProvider"/> in <paramref name="assembly"/>.
  /// </summary>
  public static IReadOnlyList<Type> CodeFixProviders(Assembly assembly) =>
    assembly
      .GetTypes()
      .Where(t => !t.IsAbstract && typeof(CodeFixProvider).IsAssignableFrom(t))
      .OrderBy(t => t.FullName, StringComparer.Ordinal)
      .ToList();

  /// <summary>
  /// The names of the fixes in <paramref name="assembly"/> that offer no Fix All
  /// provider, or one that can't fix a whole solution.
  /// </summary>
  public static IReadOnlyList<string> WithoutSolutionFixAll(Assembly assembly) =>
    CodeFixProviders(assembly)
      .Where(t =>
        ((CodeFixProvider)Activator.CreateInstance(t)!).GetFixAllProvider() is not { } provider
        || !provider.GetSupportedFixAllScopes().Contains(FixAllScope.Solution)
      )
      .Select(t => t.Name)
      .ToList();
}
