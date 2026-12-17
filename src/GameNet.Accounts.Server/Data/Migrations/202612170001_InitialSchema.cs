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
            constraints: table =>
            {
                table.PrimaryKey("PK_vault_state", x => x.Id);
            });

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
            constraints: table =>
            {
                table.PrimaryKey("PK_managed_accounts", x => x.Id);
            });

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
            constraints: table =>
            {
                table.PrimaryKey("PK_managed_devices", x => x.Id);
            });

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
                table.ForeignKey(
                    name: "FK_account_assignments_managed_accounts_AccountId",
                    column: x => x.AccountId,
                    principalTable: "managed_accounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_account_assignments_managed_devices_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "managed_devices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_managed_accounts_ServiceId_IsEnabled",
            table: "managed_accounts",
            columns: new[] { "ServiceId", "IsEnabled" });

        migrationBuilder.CreateIndex(
            name: "IX_managed_devices_StationCode",
            table: "managed_devices",
            column: "StationCode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_managed_devices_DeviceCertificateThumbprint",
            table: "managed_devices",
            column: "DeviceCertificateThumbprint",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_account_assignments_Device_Service_Active",
            table: "account_assignments",
            columns: new[] { "DeviceId", "ServiceId" },
            unique: true,
            filter: "\"IsEnabled\" = TRUE");

        migrationBuilder.CreateIndex(
            name: "IX_account_assignments_Account_Active",
            table: "account_assignments",
            column: "AccountId",
            unique: true,
            filter: "\"IsEnabled\" = TRUE");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "vault_state");
        migrationBuilder.DropTable(name: "account_assignments");
        migrationBuilder.DropTable(name: "managed_accounts");
        migrationBuilder.DropTable(name: "managed_devices");
    }
}
