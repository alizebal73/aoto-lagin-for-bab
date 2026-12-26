using GameNet.Accounts.Server.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GameNet.Accounts.Server.Data.Migrations;

[DbContext(typeof(GameNetDbContext))]
[Migration("202612250002_AllowSharedAccountAssignments")]
public sealed class AllowSharedAccountAssignments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_account_assignments_Account_Active",
            table: "account_assignments");

        migrationBuilder.CreateIndex(
            name: "IX_account_assignments_Account_Active",
            table: "account_assignments",
            column: "AccountId",
            filter: "\"IsEnabled\" = TRUE");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_account_assignments_Account_Active",
            table: "account_assignments");

        migrationBuilder.CreateIndex(
            name: "IX_account_assignments_Account_Active",
            table: "account_assignments",
            column: "AccountId",
            unique: true,
            filter: "\"IsEnabled\" = TRUE");
    }
}
