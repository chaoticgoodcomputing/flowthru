namespace Flowthru.Data.Catalog;

/// <summary>
/// What an item's declaration restricts flows to doing with it:
/// <c>.ReadOnly()</c>, <c>.WriteOnly()</c>, <c>.MaxWriters(n)</c> and
/// <c>.MaxReaders(n)</c>. A restriction is a declared value, not a requirement
/// on the binding: any binding satisfies it, so it is decided from the
/// declaration alone, in every environment, without building an adapter.
/// </summary>
/// <remarks>
/// <para>
/// A step that writes a read-only item, or reads a write-only one, is a build
/// error where the analyzers can read the declaration (FT1102, FT1415), and
/// fails hermetic pre-flight otherwise (FT3010). The declared item also
/// refuses the operation at run time, for calls made outside a flow.
/// </para>
/// <para>
/// What an item needs its binding to <em>do</em> (persist, stream, stage) is a
/// capability opt-in such as <c>.Persistent()</c> or <c>.Streamable()</c>,
/// which the compiler checks on every environment's binding.
/// </para>
/// </remarks>
public sealed record ItemConstraints
{
  /// <summary>No restrictions.</summary>
  public static ItemConstraints Empty { get; } = new();

  /// <summary><c>true</c> when no step may write the item (<c>.ReadOnly()</c>).</summary>
  public bool ReadOnly { get; init; }

  /// <summary><c>true</c> when no step may read the item (<c>.WriteOnly()</c>).</summary>
  public bool WriteOnly { get; init; }

  /// <summary>
  /// The most steps that may write the item's store at once
  /// (<c>.MaxWriters(n)</c>), or <c>null</c> for the binding's own limit. A
  /// ceiling: it can lower the binding's capacity, never raise it.
  /// </summary>
  public int? MaxWriters { get; init; }

  /// <summary>
  /// The most steps that may read the item's store at once
  /// (<c>.MaxReaders(n)</c>), or <c>null</c> for the binding's own limit. A
  /// ceiling, like <see cref="MaxWriters"/>.
  /// </summary>
  public int? MaxReaders { get; init; }

  /// <summary><c>true</c> when the declaration restricts nothing.</summary>
  public bool IsEmpty => this == Empty;

  /// <summary>These restrictions, with the item made read-only.</summary>
  internal ItemConstraints WithReadOnly(string label) =>
    WriteOnly
      ? throw Contradiction(label)
      : this with
      {
        ReadOnly = true,
      };

  /// <summary>These restrictions, with the item made write-only.</summary>
  internal ItemConstraints WithWriteOnly(string label) =>
    ReadOnly
      ? throw Contradiction(label)
      : this with
      {
        WriteOnly = true,
      };

  /// <summary>These restrictions, with at most <paramref name="writers"/> concurrent writers.</summary>
  internal ItemConstraints WithMaxWriters(int writers)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(writers, 1);
    return this with { MaxWriters = Math.Min(writers, MaxWriters ?? int.MaxValue) };
  }

  /// <summary>These restrictions, with at most <paramref name="readers"/> concurrent readers.</summary>
  internal ItemConstraints WithMaxReaders(int readers)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(readers, 1);
    return this with { MaxReaders = Math.Min(readers, MaxReaders ?? int.MaxValue) };
  }

  private static InvalidOperationException Contradiction(string label) =>
    new(
      $"Item '{label}' is declared both .ReadOnly() and .WriteOnly(), so no step could "
        + "use it. Declare at most one."
    );
}
