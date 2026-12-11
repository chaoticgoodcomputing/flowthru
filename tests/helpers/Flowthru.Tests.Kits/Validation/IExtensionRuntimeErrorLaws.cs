using Flowthru.Validation.Runtime;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws an extension's <see cref="IExtensionRuntimeError"/> variants must
/// satisfy: each describes itself, the extension routes them under one
/// category, and each has its own FT&lt;EXT&gt;4nnn code. Core renders and
/// classifies them only through these members, so a blank message or a
/// shared code reaches the user as a blank or ambiguous diagnostic.
/// </summary>
/// <remarks>
/// A subclass returns one instance of every variant from <see cref="Variants"/>
/// (two of one variant, with different data, shows its code is fixed).
/// </remarks>
[LawsFor(typeof(IExtensionRuntimeError))]
public abstract class IExtensionRuntimeErrorLaws
{
  /// <summary>One instance of every variant of the extension's runtime error.</summary>
  protected abstract IEnumerable<IExtensionRuntimeError> Variants { get; }

  private IReadOnlyList<IExtensionRuntimeError> Samples => Variants.ToList();

  /// <summary>Every variant describes the failure.</summary>
  [Test]
  public void MessageIsNonBlankLaw() =>
    ExtensionErrorLaws.MessagesAreNonBlank([.. Samples.Select(e => (e.GetType(), e.Message))]);

  /// <summary>The extension's variants share one lower-case category.</summary>
  [Test]
  public void OneCategoryPerExtensionLaw() =>
    ExtensionErrorLaws.OneCategoryPerExtension([.. Samples.Select(e => e.Category)]);

  /// <summary>Each variant has its own runtime code in the extension's namespace.</summary>
  [Test]
  public void CodesAreDistinctAndNamespacedLaw() =>
    ExtensionErrorLaws.CodesAreDistinctAndNamespaced(
      [.. Samples.Select(e => (e.GetType(), e.DiagnosticCode))],
      '4'
    );

  /// <summary>Every variant of the extension's error family is sampled.</summary>
  [Test]
  public void EveryVariantIsSampledLaw() =>
    ExtensionErrorLaws.EveryVariantIsSampled(
      [.. Samples.Select(e => e.GetType())],
      typeof(IExtensionRuntimeError)
    );

  /// <summary>Wrapped as Core's runtime error, the variant keeps its message.</summary>
  [Test]
  public void WrapsAsCoreRuntimeErrorLaw()
  {
    foreach (var error in Samples)
      Assert.That(new RuntimeError.ExtensionError(error).Message, Is.EqualTo(error.Message));
  }
}
