using ContractManagement.Infrastructure.Persistence.Application.Models;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

public partial class MasterDbContext
{
    public virtual DbSet<QuotationRecord> QuotationRecords => Set<QuotationRecord>();
    public virtual DbSet<QuotationVersionRecord> QuotationVersions => Set<QuotationVersionRecord>();
    public virtual DbSet<QuotationItemSnapshot> QuotationItemSnapshots => Set<QuotationItemSnapshot>();
    public virtual DbSet<QuotationAccessLink> QuotationAccessLinks => Set<QuotationAccessLink>();
    public virtual DbSet<QuotationCustomerResponse> QuotationCustomerResponses => Set<QuotationCustomerResponse>();
    public virtual DbSet<QuotationContractOrigin> QuotationContractOrigins => Set<QuotationContractOrigin>();

    private static void ConfigureInternalQuotationEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QuotationRecord>(entity =>
        {
            entity.ToTable("QuotationRecord", table => table.HasCheckConstraint("CK_QuotationRecord_CustomerId", "[CustomerId] > 0"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Number).HasMaxLength(50).IsUnicode(false).IsRequired();
            entity.HasIndex(x => x.Number).IsUnique();
            entity.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2");
            entity.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<QuotationVersionRecord>().WithMany().HasForeignKey(x => x.CurrentVersionId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<QuotationVersionRecord>(entity =>
        {
            entity.ToTable("QuotationVersion", table =>
            {
                table.HasCheckConstraint("CK_QuotationVersion_Status", "[Status] IN ('Draft','Sent','Viewed','Accepted','Rejected','Expired')");
                table.HasCheckConstraint("CK_QuotationVersion_Amounts", "[Subtotal] >= 0 AND [DiscountAmount] >= 0 AND [TaxAmount] >= 0 AND [GrandTotal] >= 0");
            });
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.QuotationId, x.VersionNumber }).IsUnique();
            entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
            entity.Property(x => x.CurrencyCode).HasMaxLength(3).IsUnicode(false).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(20).IsUnicode(false).IsRequired();
            entity.Property(x => x.Subtotal).HasPrecision(18, 2);
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.TaxAmount).HasPrecision(18, 2);
            entity.Property(x => x.GrandTotal).HasPrecision(18, 2);
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.Property(x => x.TableColumnsJson).HasColumnType("nvarchar(max)");
            entity.Property(x => x.SectionsJson).HasColumnType("nvarchar(max)");
            entity.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.SentAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.ViewedAtUtc).HasColumnType("datetime2");
            entity.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.QuotationVersionId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.AccessLinks).WithOne().HasForeignKey(x => x.QuotationVersionId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.CustomerResponse).WithOne().HasForeignKey<QuotationCustomerResponse>(x => x.QuotationVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<QuotationItemSnapshot>(entity =>
        {
            entity.ToTable("QuotationItemSnapshot", table => table.HasCheckConstraint("CK_QuotationItemSnapshot_Quantity", "[Quantity] > 0"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ProductCode).HasMaxLength(50);
            entity.Property(x => x.SectionKey).HasMaxLength(36);
            entity.Property(x => x.GroupName).HasMaxLength(200);
            entity.Property(x => x.ColumnValuesJson).HasColumnType("nvarchar(max)");
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.Property(x => x.Unit).HasMaxLength(50);
            entity.Property(x => x.Quantity).HasPrecision(18, 3);
            entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.TaxRate).HasPrecision(9, 4);
            entity.Property(x => x.LineTotal).HasPrecision(18, 2);
            entity.HasIndex(x => x.ProductId);
            entity.HasIndex(x => x.ServiceId);
        });

        modelBuilder.Entity<QuotationAccessLink>(entity =>
        {
            entity.ToTable("QuotationAccessLink");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.ExpiresAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.RevokedAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.DeliveryStatus).HasMaxLength(20).IsUnicode(false).IsRequired();
            entity.Property(x => x.DeliveryError).HasMaxLength(1000);
        });

        modelBuilder.Entity<QuotationCustomerResponse>(entity =>
        {
            entity.ToTable("QuotationCustomerResponse", table => table.HasCheckConstraint("CK_QuotationCustomerResponse_Response", "[Response] IN ('Accepted','Rejected')"));
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.QuotationVersionId).IsUnique();
            entity.Property(x => x.Response).HasMaxLength(20).IsUnicode(false).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(1000);
            entity.Property(x => x.RespondedAtUtc).HasColumnType("datetime2");
        });

        modelBuilder.Entity<QuotationContractOrigin>(entity =>
        {
            entity.ToTable("QuotationContractOrigin");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.QuotationVersionId).IsUnique();
            entity.HasIndex(x => x.ContractId).IsUnique();
            entity.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            entity.Property(x => x.TermsSnapshot).HasMaxLength(4000);
            entity.HasOne<QuotationVersionRecord>().WithMany().HasForeignKey(x => x.QuotationVersionId).OnDelete(DeleteBehavior.Restrict);
        });
    }

}
