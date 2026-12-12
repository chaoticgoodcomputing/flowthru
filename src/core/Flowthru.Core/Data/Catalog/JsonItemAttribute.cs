using System.Diagnostics.CodeAnalysis;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Marks a partial <see cref="IItem{T}"/> property as JSON-backed. The
/// source generator emits the property body,
/// <c>Declare(Item.Of&lt;T&gt;("Name").Bind(b =&gt; b.Json().OnLocal(LocalRoot.Data).At("path")))</c>:
/// the label is the property name and the container type is the property's.
/// </summary>
/// <remarks>
/// <para>
/// The path is a binding value like any other: a relative path is under the
/// well-known root <see cref="LocalRoot.Data"/>, an absolute one is bound
/// with <c>AtPath</c>, and <c>Flowthru:Catalog:&lt;Name&gt;:Path</c>
/// overrides it. Declare the item
/// by hand when it needs checks, constraints or another format.
/// </para>
/// <para>
/// Apply to <c>partial IItem&lt;TContainer&gt; { get; }</c> declarations
/// inside a <see cref="CatalogAbstract"/>-derived class. The generator
/// requires the property to be:
/// <list type="bullet">
///   <item>declared as <c>partial</c></item>
///   <item>typed <c>IItem&lt;IEnumerable&lt;TRow&gt;&gt;</c> for collections, or <c>IItem&lt;T&gt;</c> for singletons</item>
///   <item>declared inside a partial class derived from <c>CatalogAbstract</c></item>
/// </list>
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
[ExcludeFromCodeCoverage] // Decorator only; behaviour exercised through CatalogPropertyGenerator output.
public sealed class JsonItemAttribute : Attribute
{
  /// <summary>The JSON file path: relative to <see cref="LocalRoot.Data"/>, or absolute.</summary>
  public string Path { get; }

  public JsonItemAttribute(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
    {
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    }
    Path = path;
  }
}
