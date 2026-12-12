using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// How <see cref="SubprocessInstalledPackageProbe"/> reads the distribution
/// list its interpreter prints, without spawning one.
/// </summary>
[TestFixture]
[Category("Python")]
public class InstalledPackageProbeTests
{
  [Test]
  public void ADistributionListedTwice_KeepsTheFirstCopy_TheOnePythonImports()
  {
    // importlib.metadata lists distributions in sys.path order; Python
    // imports the first copy it finds, so that is the installed version.
    const string listed = """
      [{"name": "six", "version": "1.17.0"}, {"name": "six", "version": "1.10.0"}]
      """;

    var installed = SubprocessInstalledPackageProbe.Parse(listed);

    Assert.That(installed!["six"], Is.EqualTo("1.17.0"));
  }

  [Test]
  public void Names_AreNormalizedPerPep503()
  {
    const string listed = """
      [{"name": "typing_extensions", "version": "4.12.0"}, {"name": "Ruamel.Yaml", "version": "0.18.0"}]
      """;

    var installed = SubprocessInstalledPackageProbe.Parse(listed);

    Assert.That(installed!.Keys, Is.EquivalentTo(new[] { "typing-extensions", "ruamel-yaml" }));
  }

  [Test]
  public void TwoSpellingsOfOneName_AreOneDistribution_FirstWins()
  {
    const string listed = """
      [{"name": "typing_extensions", "version": "4.12.0"}, {"name": "Typing-Extensions", "version": "4.0.0"}]
      """;

    var installed = SubprocessInstalledPackageProbe.Parse(listed);

    Assert.That(installed!["typing-extensions"], Is.EqualTo("4.12.0"));
  }

  [Test]
  public void AMalformedList_IsNull()
  {
    Assert.That(SubprocessInstalledPackageProbe.Parse("{\"not\": \"a list\"}"), Is.Null);
    Assert.That(SubprocessInstalledPackageProbe.Parse("not json"), Is.Null);
  }

  [Test]
  public void TheScript_ToleratesDistributionsWithNoNameMetadata()
  {
    // d.metadata['Name'] on a missing key is deprecated, and raises KeyError on newer Pythons.
    Assert.That(
      SubprocessInstalledPackageProbe.ListDistributionsScript,
      Does.Contain("d.metadata.get('Name')").And.Not.Contain("d.metadata['Name']")
    );
  }
}
