using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddSubStepTemplateItemAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubStepTemplateItemAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SubStepTemplateItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OriginalFileName = table.Column<string>(type: "TEXT", nullable: false),
                    StoredFileName = table.Column<string>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    Caption = table.Column<string>(type: "TEXT", nullable: true),
                    UploadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplateItemAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubStepTemplateItemAttachments_SubStepTemplateItems_SubStepTemplateItemId",
                        column: x => x.SubStepTemplateItemId,
                        principalTable: "SubStepTemplateItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplateItemAttachments_SubStepTemplateItemId",
                table: "SubStepTemplateItemAttachments",
                column: "SubStepTemplateItemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubStepTemplateItemAttachments");
        }
    }
}
