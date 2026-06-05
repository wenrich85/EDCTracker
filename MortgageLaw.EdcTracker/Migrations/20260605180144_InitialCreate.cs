using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "edc");

            migrationBuilder.CreateTable(
                name: "Lenders",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lenders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Runs",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LenderClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnvironmentType = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    WorkflowTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowTemplateVersion = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ParentRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SubStepTemplates",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemplateStepKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    EnvironmentType = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Templates",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    EnvironmentType = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Contacts",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LenderClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contacts_Lenders_LenderClientId",
                        column: x => x.LenderClientId,
                        principalSchema: "edc",
                        principalTable: "Lenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EncompassEnvironments",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LenderClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnvironmentType = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    InstanceId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ClientIdEnc = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    ClientSecretEnc = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    CredentialsReceivedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastProbeUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastProbeSuccess = table.Column<bool>(type: "bit", nullable: true),
                    LastProbeError = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EncompassEnvironments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EncompassEnvironments_Lenders_LenderClientId",
                        column: x => x.LenderClientId,
                        principalSchema: "edc",
                        principalTable: "Lenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RunEvents",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OnboardingRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RunEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RunEvents_Runs_OnboardingRunId",
                        column: x => x.OnboardingRunId,
                        principalSchema: "edc",
                        principalTable: "Runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Steps",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OnboardingRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemplateStepKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerRole = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BlockerReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    StartedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Steps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Steps_Runs_OnboardingRunId",
                        column: x => x.OnboardingRunId,
                        principalSchema: "edc",
                        principalTable: "Runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubStepTemplateItems",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubStepTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerRole = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplateItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubStepTemplateItems_SubStepTemplates_SubStepTemplateId",
                        column: x => x.SubStepTemplateId,
                        principalSchema: "edc",
                        principalTable: "SubStepTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EmailDrafts",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OnboardingRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TemplateKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ToCsv = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CcCsv = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ApprovedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DismissedUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailDrafts_Runs_OnboardingRunId",
                        column: x => x.OnboardingRunId,
                        principalSchema: "edc",
                        principalTable: "Runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EmailDrafts_Steps_WorkflowStepId",
                        column: x => x.WorkflowStepId,
                        principalSchema: "edc",
                        principalTable: "Steps",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StepEvents",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WorkflowStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StepEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StepEvents_Steps_WorkflowStepId",
                        column: x => x.WorkflowStepId,
                        principalSchema: "edc",
                        principalTable: "Steps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubSteps",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerRole = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BlockerReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SourceTemplateItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubSteps_Steps_WorkflowStepId",
                        column: x => x.WorkflowStepId,
                        principalSchema: "edc",
                        principalTable: "Steps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubStepTemplateItemAttachments",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubStepTemplateItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StoredFileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Caption = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UploadedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubStepTemplateItemAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubStepTemplateItemAttachments_SubStepTemplateItems_SubStepTemplateItemId",
                        column: x => x.SubStepTemplateItemId,
                        principalSchema: "edc",
                        principalTable: "SubStepTemplateItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Attachments",
                schema: "edc",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowSubStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OriginalFileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StoredFileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Caption = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UploadedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attachments_Steps_WorkflowStepId",
                        column: x => x.WorkflowStepId,
                        principalSchema: "edc",
                        principalTable: "Steps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Attachments_SubSteps_WorkflowSubStepId",
                        column: x => x.WorkflowSubStepId,
                        principalSchema: "edc",
                        principalTable: "SubSteps",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_WorkflowStepId",
                schema: "edc",
                table: "Attachments",
                column: "WorkflowStepId");

            migrationBuilder.CreateIndex(
                name: "IX_Attachments_WorkflowSubStepId",
                schema: "edc",
                table: "Attachments",
                column: "WorkflowSubStepId");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_LenderClientId_Email",
                schema: "edc",
                table: "Contacts",
                columns: new[] { "LenderClientId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_OnboardingRunId_CreatedUtc",
                schema: "edc",
                table: "EmailDrafts",
                columns: new[] { "OnboardingRunId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_OnboardingRunId_Status",
                schema: "edc",
                table: "EmailDrafts",
                columns: new[] { "OnboardingRunId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_WorkflowStepId",
                schema: "edc",
                table: "EmailDrafts",
                column: "WorkflowStepId");

            migrationBuilder.CreateIndex(
                name: "IX_EncompassEnvironments_LenderClientId_EnvironmentType",
                schema: "edc",
                table: "EncompassEnvironments",
                columns: new[] { "LenderClientId", "EnvironmentType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_Slug",
                schema: "edc",
                table: "Lenders",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RunEvents_OnboardingRunId_OccurredUtc",
                schema: "edc",
                table: "RunEvents",
                columns: new[] { "OnboardingRunId", "OccurredUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Runs_LenderClientId_EnvironmentType",
                schema: "edc",
                table: "Runs",
                columns: new[] { "LenderClientId", "EnvironmentType" });

            migrationBuilder.CreateIndex(
                name: "IX_StepEvents_WorkflowStepId",
                schema: "edc",
                table: "StepEvents",
                column: "WorkflowStepId");

            migrationBuilder.CreateIndex(
                name: "IX_Steps_OnboardingRunId_SequenceNumber",
                schema: "edc",
                table: "Steps",
                columns: new[] { "OnboardingRunId", "SequenceNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_SubSteps_WorkflowStepId_SequenceNumber",
                schema: "edc",
                table: "SubSteps",
                columns: new[] { "WorkflowStepId", "SequenceNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplateItemAttachments_SubStepTemplateItemId",
                schema: "edc",
                table: "SubStepTemplateItemAttachments",
                column: "SubStepTemplateItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplateItems_SubStepTemplateId_SequenceNumber",
                schema: "edc",
                table: "SubStepTemplateItems",
                columns: new[] { "SubStepTemplateId", "SequenceNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_SubStepTemplates_TemplateStepKey_EnvironmentType",
                schema: "edc",
                table: "SubStepTemplates",
                columns: new[] { "TemplateStepKey", "EnvironmentType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Templates_EnvironmentType_Version",
                schema: "edc",
                table: "Templates",
                columns: new[] { "EnvironmentType", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Attachments",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "Contacts",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "EmailDrafts",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "EncompassEnvironments",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "RunEvents",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "StepEvents",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "SubStepTemplateItemAttachments",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "Templates",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "SubSteps",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "Lenders",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "SubStepTemplateItems",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "Steps",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "SubStepTemplates",
                schema: "edc");

            migrationBuilder.DropTable(
                name: "Runs",
                schema: "edc");
        }
    }
}
