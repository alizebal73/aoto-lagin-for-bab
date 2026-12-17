using GameNet.Accounts.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Data;

public sealed class GameNetDbContext(DbContextOptions<GameNetDbContext> options)
    : DbContext(options)
{
    public DbSet<VaultState> VaultStates => Set<VaultState>();
    public DbSet<ManagedAccount> Accounts => Set<ManagedAccount>();
    public DbSet<ManagedDevice> Devices => Set<ManagedDevice>();
    public DbSet<AccountAssignment> Assignments => Set<AccountAssignment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VaultState>(entity =>
        {
            entity.ToTable("vault_state");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.HeaderJson).IsRequired();
        });

        modelBuilder.Entity<ManagedAccount>(entity =>
        {
            entity.ToTable("managed_accounts");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ServiceId).HasMaxLength(80).IsRequired();
            entity.Property(item => item.EncryptedRecord).HasColumnType("bytea").IsRequired();
            entity.Property(item => item.SecretKeyVersion).IsRequired();
            entity.HasIndex(item => new { item.ServiceId, item.IsEnabled });
        });

        modelBuilder.Entity<ManagedDevice>(entity =>
        {
            entity.ToTable("managed_devices");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.StationCode).HasMaxLength(32).IsRequired();
            entity.Property(item => item.DisplayName).HasMaxLength(80).IsRequired();
            entity.Property(item => item.StaticIpAddress).HasMaxLength(45);
            entity.Property(item => item.DeviceCertificateThumbprint).HasMaxLength(128);
            entity.Property(item => item.DevicePublicKey).HasColumnType("bytea");
            entity.Property(item => item.EnrollmentTokenHash).HasColumnType("bytea");
            entity.HasIndex(item => item.StationCode).IsUnique();
            entity.HasIndex(item => item.DeviceCertificateThumbprint).IsUnique();
        });

        modelBuilder.Entity<AccountAssignment>(entity =>
        {
            entity.ToTable("account_assignments");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ServiceId).HasMaxLength(80).IsRequired();
            entity.HasIndex(item => new { item.DeviceId, item.ServiceId })
                .IsUnique()
                .HasFilter("\"IsEnabled\" = TRUE")
                .HasDatabaseName("IX_account_assignments_Device_Service_Active");
            entity.HasIndex(item => item.AccountId)
                .IsUnique()
                .HasFilter("\"IsEnabled\" = TRUE")
                .HasDatabaseName("IX_account_assignments_Account_Active");
            entity.HasOne<ManagedDevice>()
                .WithMany()
                .HasForeignKey(item => item.DeviceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ManagedAccount>()
                .WithMany()
                .HasForeignKey(item => item.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
