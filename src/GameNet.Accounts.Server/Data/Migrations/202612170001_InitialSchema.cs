using GameNet.Accounts.Server.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GameNet.Accounts.Server.Data.Migrations;

[DbContext(typeof(GameNetDbContext))]
[Migration("202612170001_InitialSchema")]
public sealed class InitialSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "vault_state",
            columns: table => new
            {
                Id = table.Column<short>(type: "smallint", nullable: false),
                HeaderJson = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_vault_state", x => x.Id));

        migrationBuilder.CreateTable(
            name: "managed_accounts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                EncryptedRecord = table.Column<byte[]>(type: "bytea", nullable: false),
                SecretKeyVersion = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_managed_accounts", x => x.Id));

        migrationBuilder.CreateTable(
            name: "managed_devices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StationCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                StaticIpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                DeviceCertificateThumbprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DevicePublicKey = table.Column<byte[]>(type: "bytea", nullable: true),
                EnrollmentTokenHash = table.Column<byte[]>(type: "bytea", nullable: true),
                EnrollmentTokenExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EnrolledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                LastSeenAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_managed_devices", x => x.Id));

        migrationBuilder.CreateTable(
            name: "account_assignments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                MaxConcurrentSessions = table.Column<int>(type: "integer", nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_assignments", x => x.Id);
                table.ForeignKey(name: "FK_account_assignments_managed_accounts_AccountId", column: x => x.AccountId,
                    principalTable: "managed_accounts", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey(name: "FK_account_assignments_managed_devices_DeviceId", column: x => x.DeviceId,
                    principalTable: "managed_devices", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "launcher_profiles",
            columns: table => new
            {
                ServiceId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                ExecutablePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                SignerCertificateSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_launcher_profiles", x => x.ServiceId));

        migrationBuilder.CreateTable(
            name: "audit_events",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Actor = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                Action = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                EntityType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                EntityId = table.Column<Guid>(type: "uuid", nullable: true),
                Summary = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_audit_events", x => x.Id));

        migrationBuilder.CreateTable(
            name: "device_request_nonces",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                NonceHash = table.Column<byte[]>(type: "bytea", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_device_request_nonces", x => x.Id);
                table.ForeignKey(name: "FK_device_request_nonces_managed_devices_DeviceId", column: x => x.DeviceId,
                    principalTable: "managed_devices", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_managed_accounts_ServiceId_IsEnabled", "managed_accounts", new[] { "ServiceId", "IsEnabled" });
        migrationBuilder.CreateIndex("IX_managed_devices_StationCode", "managed_devices", "StationCode", unique: true);
        migrationBuilder.CreateIndex("IX_managed_devices_DeviceCertificateThumbprint", "managed_devices", "DeviceCertificateThumbprint", unique: true);
        migrationBuilder.CreateIndex("IX_account_assignments_Device_Service_Active", "account_assignments",
            new[] { "DeviceId", "ServiceId" }, unique: true, filter: "\"IsEnabled\" = TRUE");
        migrationBuilder.CreateIndex("IX_account_assignments_Account_Active", "account_assignments",
            "AccountId", unique: true, filter: "\"IsEnabled\" = TRUE");
        migrationBuilder.CreateIndex("IX_audit_events_CreatedAtUtc", "audit_events", "CreatedAtUtc");
        migrationBuilder.CreateIndex("IX_audit_events_EntityType_EntityId_CreatedAtUtc", "audit_events",
            new[] { "EntityType", "EntityId", "CreatedAtUtc" });
        migrationBuilder.CreateIndex("IX_device_request_nonces_DeviceId_NonceHash", "device_request_nonces",
            new[] { "DeviceId", "NonceHash" }, unique: true);
        migrationBuilder.CreateIndex("IX_device_request_nonces_CreatedAtUtc", "device_request_nonces", "CreatedAtUtc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("device_request_nonces");
        migrationBuilder.DropTable("audit_events");
        migrationBuilder.DropTable("launcher_profiles");
        migrationBuilder.DropTable("account_assignments");
        migrationBuilder.DropTable("managed_accounts");
        migrationBuilder.DropTable("managed_devices");
        migrationBuilder.DropTable("vault_state");
    }
}
