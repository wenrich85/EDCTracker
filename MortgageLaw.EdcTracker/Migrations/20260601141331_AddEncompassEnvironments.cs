using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddEncompassEnvironments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EncompassEnvironments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LenderClientId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvironmentType = table.Column<string>(type: "TEXT", nullable: false),
                    InstanceId = table.Column<string>(type: "TEXT", nullable: false),
                    ClientIdEnc = table.Column<byte[]>(type: "BLOB", nullable: false),
                    ClientSecretEnc = table.Column<byte[]>(type: "BLOB", nullable: false),
                    CredentialsReceivedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastProbeUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastProbeSuccess = table.Column<bool>(type: "INTEGER", nullable: true),
                    LastProbeError = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EncompassEnvironments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EncompassEnvironments_Lenders_LenderClientId",
                        column: x => x.LenderClientId,
                        principalTable: "Lenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EncompassEnvironments_LenderClientId_EnvironmentType",
                table: "EncompassEnvironments",
                columns: new[] { "LenderClientId", "EnvironmentType" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EncompassEnvironments");
        }
    }
}
