using System.Data;
using Flowthru.Data.Storage.EFCore.Internal;

namespace Flowthru.Extensions.EFCore.Tests.Internal;

/// <summary>
/// Reading a live column's facets from a provider's schema table, whatever
/// numeric type the provider reports them in.
/// </summary>
[TestFixture]
public class EFCoreShapeValidatorFacetTests
{
  private static (DataTable Table, DataRow Row) SchemaRow(Type sizeType, object size)
  {
    var table = new DataTable();
    table.Columns.Add("ColumnSize", sizeType);
    table.Columns.Add("NumericPrecision", typeof(short));
    table.Columns.Add("NumericScale", typeof(short));
    var row = table.NewRow();
    row["ColumnSize"] = size;
    row["NumericPrecision"] = DBNull.Value;
    row["NumericScale"] = DBNull.Value;
    table.Rows.Add(row);
    return (table, row);
  }

  [Test]
  public void ASizeAboveIntMaxValue_ReadsAsUnbounded()
  {
    var (table, row) = SchemaRow(typeof(long), (long)int.MaxValue + 1);

    var facets = EFCoreShapeValidator.ReadFacets(table, row);

    Assert.That(facets, Is.Not.Null);
    Assert.That(facets!.Size, Is.Null);
  }

  [Test]
  public void ALongSizeWithinRange_ReadsAsItsValue()
  {
    var (table, row) = SchemaRow(typeof(long), 40L);

    Assert.That(EFCoreShapeValidator.ReadFacets(table, row)!.Size, Is.EqualTo(40));
  }
}
