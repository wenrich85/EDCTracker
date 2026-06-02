using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddSubStepTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubStepTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TemplateStepKey = table.Column<string>(type: "TEXT", nullable: false),
                    EnvironmentType = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SubStepTemplateItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SubStepTemplateId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SequenceNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerRole = table.Column<string>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplateItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubStepTemplateItems_SubStepTemplates_SubStepTemplateId",
                        column: x => x.SubStepTemplateId,
                        principalTable: "SubStepTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplateItems_SubStepTemplateId_SequenceNumber",
                table: "SubStepTemplateItems",
                columns: new[] { "SubStepTemplateId", "SequenceNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplates_TemplateStepKey_EnvironmentType",
                table: "SubStepTemplates",
                columns: new[] { "TemplateStepKey", "EnvironmentType" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubStepTemplateItems");

            migrationBuilder.DropTable(
                name: "SubStepTemplates");
        }
    }
}
