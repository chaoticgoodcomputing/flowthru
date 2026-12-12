using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Validation;

/// <summary>
/// The single resolver of how a check at a timing is honored on an access
/// path, and the <c>IItem.Checking</c> member it reads: an item gives its own
/// checks used whole, and a view gives its origin's checks with its own path.
/// </summary>
[TestFixture]
public class CheckHonoringTests
{
  private static readonly AccessPath InMemory = new AccessPath.InMemory();
  private static readonly AccessPath Streamed = new AccessPath.Streamed();
  private static readonly AccessPath InPlace = new AccessPath.InPlace();

  private static Honoring Resolve(
    CheckKind kind,
    CheckAt timing,
    AccessPath path,
    bool staged = false
  ) => CheckHonoring.Resolve(kind, timing, path, staged);

  [TestCase(CheckAt.PreFlightSample)]
  [TestCase(CheckAt.PreFlightFull)]
  [TestCase(CheckAt.OnDemand)]
  public void PreFlightAndOnDemand_ReadWhatIsStored_WhateverTheView(CheckAt timing)
  {
    foreach (var path in new[] { InMemory, Streamed, InPlace })
      Assert.That(Resolve(CheckKind.Dataset, timing, path), Is.InstanceOf<Honoring.SeparateRead>());
  }

  [Test]
  public void AWholeRead_JudgesInline_AndAStagedWholeWriteSettlesAfterWriteBeforePublishing()
  {
    Assert.That(
      Resolve(CheckKind.Dataset, CheckAt.BeforeRead, InMemory),
      Is.InstanceOf<Honoring.Inline>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.BeforeWrite, InMemory),
      Is.InstanceOf<Honoring.Inline>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.AfterWrite, InMemory, staged: true),
      Is.InstanceOf<Honoring.Staged>()
    );
  }

  [Test]
  public void AStreamedRead_JudgesRowsInline_AndDatasetChecksOnlyWhenTheStepStages()
  {
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.BeforeRead, Streamed),
      Is.InstanceOf<Honoring.Inline>()
    );
    Assert.That(
      Resolve(CheckKind.Value, CheckAt.BeforeRead, Streamed),
      Is.InstanceOf<Honoring.Inline>()
    );
    Assert.That(
      Resolve(CheckKind.Dataset, CheckAt.BeforeRead, Streamed),
      Is.InstanceOf<Honoring.Unsupported>()
    );
    Assert.That(
      Resolve(CheckKind.Dataset, CheckAt.BeforeRead, Streamed, staged: true),
      Is.InstanceOf<Honoring.Staged>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.AfterWrite, Streamed),
      Is.InstanceOf<Honoring.SeparateRead>()
    );
  }

  [Test]
  public void AnInPlaceUse_ReadsSeparately_AndNeedsStagingToJudgeBeforeAWrite()
  {
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.BeforeRead, InPlace),
      Is.InstanceOf<Honoring.SeparateRead>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.AfterWrite, InPlace),
      Is.InstanceOf<Honoring.SeparateRead>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.BeforeWrite, InPlace),
      Is.InstanceOf<Honoring.Unsupported>()
    );
    Assert.That(
      Resolve(CheckKind.Row, CheckAt.BeforeWrite, InPlace, staged: true),
      Is.InstanceOf<Honoring.Staged>()
    );
  }

  public sealed record Row : IStructuredSerializable
  {
    public int Id { get; init; }
  }

  [Test]
  public void AnItem_GivesItsOwnChecks_UsedWhole()
  {
    var item = TestItems.Bind(
      Item.Of<IEnumerable<Row>>("rows")
        .Streamable()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("rows.json"))
    );

    var checking = ((IItem)item).Checking;

    Assert.That(checking.Declared, Is.SameAs(item));
    Assert.That(checking.Path, Is.InstanceOf<AccessPath.InMemory>());
  }

  [Test]
  public void AStreamView_GivesItsOriginsChecks_Streamed()
  {
    var item = TestItems.Bind(
      Item.Of<IEnumerable<Row>>("rows")
        .Streamable()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("rows.json"))
    );

    var checking = ((IItem)item.AsStream()).Checking;

    Assert.That(checking.Declared, Is.SameAs(item));
    Assert.That(checking.Path, Is.InstanceOf<AccessPath.Streamed>());
  }
}
