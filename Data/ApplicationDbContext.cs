using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using smart_inventory.Models.Entities;
using smart_inventory.Models.Identity;

namespace smart_inventory.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockBatch> StockBatches => Set<StockBatch>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseDetail> PurchaseDetails => Set<PurchaseDetail>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleDetail> SaleDetails => Set<SaleDetail>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<EmailVerificationOtp> EmailVerificationOtps => Set<EmailVerificationOtp>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("Categories");
            entity.HasKey(category => category.CategoryId);
            entity.HasIndex(category => category.CategoryName).IsUnique();
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.ToTable("Suppliers", table =>
                table.HasCheckConstraint("CK_Suppliers_Name_NotBlank", "LEN(LTRIM(RTRIM([Name]))) > 0"));
            entity.HasKey(supplier => supplier.SupplierId);
            entity.HasIndex(supplier => supplier.Name);
            entity.Property<string>("NormalizedName")
                .HasMaxLength(150)
                .HasComputedColumnSql("LOWER(LTRIM(RTRIM([Name])))", stored: true);
            entity.HasIndex("NormalizedName").IsUnique().HasFilter(null);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("Products");
            entity.HasKey(product => product.ProductId);
            entity.Property(product => product.MinimumStock).HasPrecision(18, 3);
            entity.HasIndex(product => new { product.CategoryId, product.ProductName }).IsUnique();
            entity.HasOne(product => product.Category)
                .WithMany(category => category.Products)
                .HasForeignKey(product => product.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StockBatch>(entity =>
        {
            entity.ToTable("StockBatches");
            entity.HasKey(batch => batch.BatchId);
            entity.Property(batch => batch.QuantityAvailable).HasPrecision(18, 3);
            entity.Property(batch => batch.UnitPurchaseCost).HasPrecision(18, 2);
            entity.HasIndex(batch => new { batch.ProductId, batch.BatchNumber }).IsUnique();
            entity.HasIndex(batch => new { batch.ExpiryDate, batch.ProductId });
            entity.HasOne(batch => batch.Product)
                .WithMany(product => product.StockBatches)
                .HasForeignKey(batch => batch.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Purchase>(entity =>
        {
            entity.ToTable("Purchases");
            entity.HasKey(purchase => purchase.PurchaseId);
            entity.Property(purchase => purchase.SubmissionKey).HasDefaultValueSql("NEWID()");
            entity.HasIndex(purchase => purchase.SubmissionKey).IsUnique();
            entity.Property(purchase => purchase.TotalAmount).HasPrecision(18, 2);
            entity.HasIndex(purchase => purchase.PurchaseDate);
            entity.HasOne(purchase => purchase.Supplier)
                .WithMany(supplier => supplier.Purchases)
                .HasForeignKey(purchase => purchase.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(purchase => purchase.User)
                .WithMany(user => user.Purchases)
                .HasForeignKey(purchase => purchase.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseDetail>(entity =>
        {
            entity.ToTable("PurchaseDetails");
            entity.HasKey(detail => detail.PurchaseDetailId);
            entity.Property(detail => detail.Quantity).HasPrecision(18, 3);
            entity.Property(detail => detail.UnitCost).HasPrecision(18, 2);
            entity.HasOne(detail => detail.Purchase)
                .WithMany(purchase => purchase.PurchaseDetails)
                .HasForeignKey(detail => detail.PurchaseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(detail => detail.StockBatch)
                .WithMany(batch => batch.PurchaseDetails)
                .HasForeignKey(detail => detail.BatchId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Sale>(entity =>
        {
            entity.ToTable("Sales");
            entity.HasKey(sale => sale.SaleId);
            entity.Property(sale => sale.TotalAmount).HasPrecision(18, 2);
            entity.HasIndex(sale => sale.SaleDate);
            entity.HasOne(sale => sale.User)
                .WithMany(user => user.Sales)
                .HasForeignKey(sale => sale.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SaleDetail>(entity =>
        {
            entity.ToTable("SaleDetails");
            entity.HasKey(detail => detail.SaleDetailId);
            entity.Property(detail => detail.Quantity).HasPrecision(18, 3);
            entity.Property(detail => detail.UnitSalePrice).HasPrecision(18, 2);
            entity.HasOne(detail => detail.Sale)
                .WithMany(sale => sale.SaleDetails)
                .HasForeignKey(detail => detail.SaleId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(detail => detail.StockBatch)
                .WithMany(batch => batch.SaleDetails)
                .HasForeignKey(detail => detail.BatchId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(log => log.AuditId);
            entity.Property(log => log.AuditId).ValueGeneratedOnAdd();
            entity.Property(log => log.OldValues).HasColumnType("nvarchar(max)");
            entity.Property(log => log.NewValues).HasColumnType("nvarchar(max)");
            entity.HasIndex(log => new { log.EntityName, log.RecordId, log.ChangedAt });
            entity.HasIndex(log => log.UserId);
            entity.HasOne(log => log.User)
                .WithMany(user => user.AuditLogs)
                .HasForeignKey(log => log.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EmailVerificationOtp>(entity =>
        {
            entity.ToTable("EmailVerificationOTPs");
            entity.HasKey(otp => otp.OtpId);
            entity.Property(otp => otp.OtpId).ValueGeneratedOnAdd();
            entity.HasIndex(otp => new { otp.UserId, otp.IsUsed, otp.ExpiresAt });
            entity.HasOne(otp => otp.User)
                .WithMany(user => user.EmailVerificationOtps)
                .HasForeignKey(otp => otp.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(user => user.FullName).HasMaxLength(150).IsRequired();
            entity.Property(user => user.ApprovalStatus).HasDefaultValue(StaffApprovalStatus.Pending);
            entity.HasIndex(user => user.IsActive);
        });
    }
}
