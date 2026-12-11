using Flowthru.Data.Schema;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;

[FlowthruSchema]
public partial record Carrier
{
  public required int Id { get; init; }
  public required string Name { get; init; }
}

[FlowthruSchema]
public partial record Shipment
{
  public required int Id { get; init; }
  public required int CarrierId { get; init; }
}

/// <summary>
/// Shipments reference carriers, both in the <c>warehouse</c> schema, and
/// <see cref="TransferRecord"/> lives in <c>public</c>: provisioning a
/// shipment table creates the carrier table its foreign key needs.
/// </summary>
public sealed class WarehouseDbContext(DbContextOptions<WarehouseDbContext> options)
  : DbContext(options)
{
  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<Carrier>(e =>
    {
      e.HasKey(c => c.Id);
      e.ToTable("carriers", "warehouse");
    });
    modelBuilder.Entity<Shipment>(e =>
    {
      e.HasKey(s => s.Id);
      e.ToTable("shipments", "warehouse");
      e.HasOne<Carrier>().WithMany().HasForeignKey(s => s.CarrierId);
    });
    modelBuilder.Entity<TransferRecord>(e =>
    {
      e.HasKey(r => r.Id);
      e.ToTable("transfer_records");
      e.Property(r => r.Amount).HasColumnName("amount_value");
    });
  }
}

/// <summary><see cref="TransferRecord"/> in the <c>staging</c> schema.</summary>
public sealed class StagingTransferDbContext(DbContextOptions<StagingTransferDbContext> options)
  : DbContext(options)
{
  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<TransferRecord>(e =>
    {
      e.HasKey(r => r.Id);
      e.ToTable("transfer_records", "staging");
      e.Property(r => r.Amount).HasColumnName("amount_value");
    });
  }
}
