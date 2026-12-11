namespace Flowthru.Data.Catalog;

/// <summary>
/// Whether a binding can be written, read from its halves' types: a format
/// half that is an <see cref="IWritableFormat"/> on a medium half that is an
/// <see cref="IWritableMedium"/>. A binding without halves (memory) can be
/// written. No I/O.
/// </summary>
internal static class BindingWritability
{
  /// <summary>
  /// Why <paramref name="binding"/> can't be written, or <c>null</c> when it
  /// can, judged from its halves.
  /// </summary>
  public static string? ReadOnlyReason<T>(IBinding<T> binding)
    where T : notnull
  {
    if (binding is not IBinding<T, object, object> halves)
      return null;
    var format = halves.FormatPart;
    var medium = halves.MediumPart;
    if (ReferenceEquals(format, medium))
      return format is IWritableFormat && medium is IWritableMedium
        ? null
        : $"its store ({binding.Format}) can only be read";
    if (format is not IWritableFormat)
      return $"its format ({binding.Format}) can only be read";
    if (medium is not IWritableMedium)
      return $"its medium ({NameOf(medium.GetType())}) can only be read";
    return null;
  }

  /// <summary>
  /// <paramref name="binding"/>'s traits, made read-only when its halves
  /// can't be written and it doesn't already say why it can't.
  /// </summary>
  public static BindingTraits Traits<T>(IBinding<T> binding)
    where T : notnull =>
    binding.Traits.ReadOnlyReason is null && ReadOnlyReason(binding) is { } reason
      ? binding.Traits with
      {
        ReadOnlyReason = reason,
      }
      : binding.Traits;

  private static string NameOf(Type type) =>
    type.IsGenericType ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)] : type.Name;
}
