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
    public DbSet<LauncherProfile> LauncherProfiles => Set<LauncherProfile>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<DeviceRequestNonce> DeviceRequestNonces => Set<DeviceRequestNonce>();

    public override int SaveChanges() => SaveChanges(true);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AddAuditEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(true, cancellationToken);

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AddAuditEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void AddAuditEvents()
    {
        var changed = ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Where(entry => entry.Entity is ManagedAccount or ManagedDevice or AccountAssignment or LauncherProfile)
            .Where(entry => entry.Entity is not ManagedDevice || entry.State != EntityState.Modified
                || entry.Properties.Any(property => property.IsModified
                    && property.Metadata.Name != nameof(ManagedDevice.LastSeenAtUtc)))
            .ToArray();

        foreach (var entry in changed)
        {
            var action = entry.State switch
            {
                EntityState.Added => "Created",
                EntityState.Modified => "Updated",
                EntityState.Deleted => "Deleted",
                _ => "Changed"
            };
            string entityType;
            Guid? entityId;
            string summary;

            switch (entry.Entity)
            {
                case ManagedAccount account:
                    entityType = "Account";
                    entityId = account.Id;
                    summary = $"service={account.ServiceId}";
                    break;
                case ManagedDevice device:
                    entityType = "Device";
                    entityId = device.Id;
                    summary = $"station={device.StationCode}";
                    break;
                case AccountAssignment assignment:
                    entityType = "Assignment";
                    entityId = assignment.Id;
                    summary = $"service={assignment.ServiceId};device={assignment.DeviceId:D}";
                    break;
                case LauncherProfile profile:
                    entityType = "LauncherProfile";
                    entityId = null;
                    summary = $"service={profile.ServiceId}";
                    break;
                default:
                    continue;
            }

            AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                CreatedAtUtc = DateTimeOffset.UtcNow,
                Actor = "manager",
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                Summary = summary
            });
        }
    }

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
                .IsUnique().HasFilter("\"IsEnabled\" = TRUE")
                .HasDatabaseName("IX_account_assignments_Device_Service_Active");
            entity.HasIndex(item => item.AccountId)
                .IsUnique().HasFilter("\"IsEnabled\" = TRUE")
                .HasDatabaseName("IX_account_assignments_Account_Active");
            entity.HasOne<ManagedDevice>().WithMany().HasForeignKey(item => item.DeviceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ManagedAccount>().WithMany().HasForeignKey(item => item.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LauncherProfile>(entity =>
        {
            entity.ToTable("launcher_profiles");
            entity.HasKey(item => item.ServiceId);
            entity.Property(item => item.ServiceId).HasMaxLength(80);
            entity.Property(item => item.ExecutablePath).HasMaxLength(500).IsRequired();
            entity.Property(item => item.SignerCertificateSha256).HasMaxLength(64).IsRequired();
        });

        modelBuilder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("audit_events");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Actor).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Action).HasMaxLength(80).IsRequired();
            entity.Property(item => item.EntityType).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Summary).HasMaxLength(240).IsRequired();
            entity.HasIndex(item => item.CreatedAtUtc);
            entity.HasIndex(item => new { item.EntityType, item.EntityId, item.CreatedAtUtc });
        });

        modelBuilder.Entity<DeviceRequestNonce>(entity =>
        {
            entity.ToTable("device_request_nonces");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.NonceHash).HasColumnType("bytea").IsRequired();
            entity.HasIndex(item => new { item.DeviceId, item.NonceHash }).IsUnique();
            entity.HasIndex(item => item.CreatedAtUtc);
            entity.HasOne<ManagedDevice>().WithMany().HasForeignKey(item => item.DeviceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
