using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Parquet;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Prelude;
using Microsoft.Extensions.Configuration;
using Parquet;

namespace Flowthru.Extensions.Parquet.Tests;

/// <summary>
/// <c>.Bind(b =&gt; b.Parquet().AtPath(…))</c> yields an inspectable
/// Parquet binding description whose options configuration can override.
/// </summary>
[TestFixture]
[Category("Parquet")]
public class ParquetBindingTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-parquet-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  [Test]
  public void Description_ExposesFormatPathAndOptions()
  {
    var options = new ParquetItemOptions<FlatRow>
    {
      RowGroupSize = 500,
      CompressionMethod = CompressionMethod.Zstd,
    };

    var binding =
      (FileBinding<IEnumerable<FlatRow>, ParquetFormat<FlatRow>, LocalMedium>)
        Item.Of<IEnumerable<FlatRow>>("Rows")
          .Bind(b => b.Parquet().WithOptions(options).OnLocal(LocalRoot.Data).At("rows.parquet"))
          .Binding!;

    Assert.That(binding.Format, Is.EqualTo("parquet"));
    Assert.That(binding.MediumPart.Path, Is.EqualTo("rows.parquet"));
    Assert.That(binding.FormatPart.Options, Is.EqualTo(options));
    Assert.That(binding.Values["RowGroupSize"], Is.EqualTo("500"));
    Assert.That(binding.Values["CompressionMethod"], Is.EqualTo("Zstd"));
  }

  [Test]
  public void AByteAddressableParquetItem_IsEncodedAsParquet()
  {
    var item = Flowthru.Tests.Kits.Catalog.TestItems.Bind(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .ByteAddressable()
        .Bind(b => b.Parquet().AtPath(Path.Combine(_root, "rows.parquet")))
    );

    Assert.That(item.InPlace().ByteEncoding, Is.EqualTo(new ByteEncoding.Parquet()));
  }

  [Test]
  public void TheFormat_StreamsReadsAndStagesWrites_ButDoesNotStreamWrites()
  {
    var format = typeof(ParquetFormat<FlatRow>);

    Assert.That(typeof(IStreamableBinding<FlatRow>).IsAssignableFrom(format));
    Assert.That(typeof(IStagedWriteBinding<IEnumerable<FlatRow>>).IsAssignableFrom(format));
    Assert.That(typeof(IStreamingSinkBinding<FlatRow>).IsAssignableFrom(format), Is.False);
  }

  [Test]
  public void Description_WithoutOptions_ReportsOnlyTheRootAndPath()
  {
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("rows.parquet"))
      .Binding!;

    Assert.That(
      binding.Values.Keys,
      Is.EquivalentTo(new[] { LocalMedium.RootKey, BindingKeys.Path })
    );
  }

  [Test]
  public void RoundTripsThroughBind()
  {
    var rows = new[]
    {
      new FlatRow
      {
        Id = 1,
        Name = "alpha",
        Value = 1.5,
      },
      new FlatRow
      {
        Id = 2,
        Name = "beta",
        Value = 2.5,
      },
    };
    var context = new BindingContext().WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("rows.parquet"))
      .Binding!;
    var adapter = context.Resolve("Rows", binding).CreateAdapter(context);

    adapter.Save(rows).Run().GetAwaiter().GetResult();
    var loaded = adapter.Load().Run().GetAwaiter().GetResult();

    Assert.That(File.Exists(Path.Combine(_root, "rows.parquet")));
    Assert.That(((EffResult<IEnumerable<FlatRow>>.Success)loaded).Value, Is.EqualTo(rows));
  }

  [Test]
  public void ConfiguredOptions_OverrideTheCodeOptions()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Rows:RowGroupSize"] = "1000",
          ["Flowthru:Catalog:Rows:CompressionMethod"] = "gzip",
          ["Flowthru:Catalog:Rows:UseDictionaryEncoding"] = "false",
          ["Flowthru:Catalog:Rows:DictionaryEncodingThreshold"] = "0.5",
        }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b =>
        b.Parquet()
          .WithOptions(new ParquetItemOptions<FlatRow> { UseBigDecimal = true })
          .OnLocal(LocalRoot.Data)
          .At("rows.parquet")
      )
      .Binding!;

    var options = (
      (FileBinding<IEnumerable<FlatRow>, ParquetFormat<FlatRow>, LocalMedium>)
        context.Resolve("Rows", binding)
    )
      .FormatPart
      .Options!;

    Assert.That(options.RowGroupSize, Is.EqualTo(1000));
    Assert.That(options.CompressionMethod, Is.EqualTo(CompressionMethod.Gzip));
    Assert.That(options.UseDictionaryEncoding, Is.False);
    Assert.That(options.DictionaryEncodingThreshold, Is.EqualTo(0.5));
    Assert.That(options.UseBigDecimal, Is.True, "Options not configured keep the code's value.");
  }

  [Test]
  public void ConfiguredOption_WithoutCodeOptions_StartsFromTheDefaults()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Rows:RowGroupSize"] = "64" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("rows.parquet"))
      .Binding!;

    var options = (
      (FileBinding<IEnumerable<FlatRow>, ParquetFormat<FlatRow>, LocalMedium>)
        context.Resolve("Rows", binding)
    )
      .FormatPart
      .Options!;

    Assert.That(options, Is.EqualTo(new ParquetItemOptions<FlatRow> { RowGroupSize = 64 }));
  }

  [Test]
  public void MalformedConfiguredOption_NamesItsKey()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Rows:RowGroupSize"] = "lots" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration);
    var binding = Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("rows.parquet"))
      .Binding!;

    Assert.That(
      () => context.Resolve("Rows", binding),
      Throws.InvalidOperationException.With.Message.Contain("RowGroupSize")
    );
  }

  [Test]
  public void WithOptions_Null_Throws()
  {
    Assert.That(
      () =>
        Item.Of<IEnumerable<FlatRow>>("Rows")
          .Bind(b => b.Parquet().WithOptions(null!).OnLocal(LocalRoot.Data).At("rows.parquet")),
      Throws.ArgumentNullException
    );
  }

  [Test]
  public void DirectoryOfParquet_UsesTheParquetPattern()
  {
    var binding = Item.Of<DirectoryOf<IEnumerable<FlatRow>>>("Parts")
      .Bind(b => b.Directory(f => f.Parquet()).OnLocal(LocalRoot.Data).At("parts"))
      .Binding!;

    Assert.That(binding.Values["FilePattern"], Is.EqualTo("*.parquet"));
  }

  [Test]
  public void TheParquetFormat_CanBeWritten() =>
    Assert.That(typeof(IWritableFormat).IsAssignableFrom(typeof(ParquetFormat<FlatRow>)), Is.True);
}
