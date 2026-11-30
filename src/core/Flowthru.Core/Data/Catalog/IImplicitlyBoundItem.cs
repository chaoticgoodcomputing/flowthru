namespace Flowthru.Data.Catalog;

/// <summary>
/// An item that may have been declared with no <c>.Bind</c>, and so bound in
/// memory implicitly. ADR 0011 allows that only for an intermediate written
/// and read within the run, which hermetic pre-flight verifies.
/// </summary>
internal interface IImplicitlyBoundItem
{
  /// <summary>The item's catalog label.</summary>
  string Label { get; }

  /// <summary>
  /// <c>true</c> when the item's catalog bound it in memory because its
  /// declaration has no <c>.Bind</c>; <c>false</c> for any binding the author
  /// chose, including an explicit <c>.Bind(b =&gt; b.Memory())</c>.
  /// </summary>
  bool BoundImplicitly { get; }
}
