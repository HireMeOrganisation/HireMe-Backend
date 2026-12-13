using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireMe.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGeneratedCvs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GeneratedCvs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CvApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    HangfireJobId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CustomInstructions = table.Column<string>(type: "text", nullable: true),
                    ScrapedJobText = table.Column<string>(type: "text", nullable: true),
                    HeavyBlueprintJson = table.Column<string>(type: "text", nullable: true),
                    RenderedHtml = table.Column<string>(type: "text", nullable: true),
                    PdfBytes = table.Column<byte[]>(type: "bytea", nullable: true),
                    HeavyModelUsed = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    WorkhorseModelUsed = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ErrorMessage = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeneratedCvs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GeneratedCvs_CvApplications_CvApplicationId",
                        column: x => x.CvApplicationId,
                        principalTable: "CvApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedCvs_CvApplicationId_CreatedAt",
                table: "GeneratedCvs",
                columns: new[] { "CvApplicationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedCvs_CvApplicationId_Version",
                table: "GeneratedCvs",
                columns: new[] { "CvApplicationId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GeneratedCvs");
        }
    }
}
