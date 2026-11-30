using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// The four built-in checks as a closed sum: each case carries its label, the
/// pre-flight tiers it can run at, the tier it picks by default and the probe
/// that answers it, so no consumer switches on label strings.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class BuiltinCheckKindTests
{
  [Test]
  public void All_ListsTheFourKinds_InChainOrder_UnderThePublicLabels()
  {
    Assert.That(
      BuiltinCheckKind.All.Select(k => k.Label),
      Is.EqualTo(
        new[]
        {
          BuiltinChecks.ShouldExist,
          BuiltinChecks.ShouldConformToSchema,
          BuiltinChecks.EveryRowShouldDeserialize,
          BuiltinChecks.WriteTargetShouldBeReachable,
        }
      )
    );
  }

  [Test]
  public void EachKind_CarriesItsTimingsAndProbe()
  {
    Assert.Multiple(() =>
    {
      AssertKind(
        BuiltinCheckKind.Exists,
        CheckTimings.PreFlight,
        CheckAt.PreFlightSample,
        BuiltinProbe.Sample
      );
      AssertKind(
        BuiltinCheckKind.ConformsToSchema,
        CheckTimings.PreFlight,
        CheckAt.PreFlightSample,
        BuiltinProbe.Sample
      );
      AssertKind(
        BuiltinCheckKind.EveryRowDeserializes,
        CheckAt.PreFlightFull,
        CheckAt.PreFlightFull,
        BuiltinProbe.AllRows
      );
      AssertKind(
        BuiltinCheckKind.WriteTargetReachable,
        CheckTimings.PreFlight,
        CheckAt.PreFlightSample,
        BuiltinProbe.WriteTarget
      );
    });
  }

  [Test]
  public void FromLabel_FindsEachKind_AndNothingElse()
  {
    foreach (var kind in BuiltinCheckKind.All)
      Assert.That(BuiltinCheckKind.FromLabel(kind.Label), Is.SameAs(kind));
    Assert.That(BuiltinCheckKind.FromLabel("should be tidy"), Is.Null);
  }

  [Test]
  public void ABuiltinCheck_DeclaredByLabel_CarriesItsKind()
  {
    var check = new BuiltinCheck(BuiltinChecks.EveryRowShouldDeserialize, CheckAt.Auto);

    Assert.That(check.Kind, Is.SameAs(BuiltinCheckKind.EveryRowDeserializes));
    Assert.That(check.Label, Is.EqualTo(BuiltinChecks.EveryRowShouldDeserialize));
  }

  [Test]
  public void ABuiltinCheck_DeclaredByAnUnknownLabel_Throws()
  {
    Assert.Throws<ArgumentException>(() => _ = new BuiltinCheck("should be tidy", CheckAt.Auto));
  }

  [Test]
  public void ResolvingByKind_AgreesWithResolvingByLabel()
  {
    ItemRole[] roles =
    [
      new ItemRole.Configuration(),
      new ItemRole.Unwritten(),
      new ItemRole.Written(),
      new ItemRole.Memory(),
    ];
    foreach (var kind in BuiltinCheckKind.All)
    foreach (var role in roles)
    {
      Assert.That(
        BuiltinChecks.Resolve(kind, CheckAt.Auto, role),
        Is.EqualTo(BuiltinChecks.Resolve(kind.Label, CheckAt.Auto, role))
      );
    }
  }

  private static void AssertKind(
    BuiltinCheckKind kind,
    CheckAt preFlight,
    CheckAt autoPreFlight,
    BuiltinProbe probe
  )
  {
    Assert.That(kind.PreFlight, Is.EqualTo(preFlight), kind.Label);
    Assert.That(kind.AutoPreFlight, Is.EqualTo(autoPreFlight), kind.Label);
    Assert.That(kind.Probe, Is.EqualTo(probe), kind.Label);
  }
}
