using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireMe.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSpaceEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SpaceEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    CvApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExternalMessageId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    FromAddress = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    FromName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ToAddress = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    MatchedRecipient = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Subject = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    BodyText = table.Column<string>(type: "text", nullable: false),
                    BodyHtml = table.Column<string>(type: "text", nullable: true),
                    IsRead = table.Column<bool>(type: "boolean", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SpaceEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SpaceEmails_CvApplications_CvApplicationId",
                        column: x => x.CvApplicationId,
                        principalTable: "CvApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SpaceEmails_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalTable: "Spaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SpaceEmails_CvApplicationId",
                table: "SpaceEmails",
                column: "CvApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SpaceEmails_SpaceId_ExternalMessageId",
                table: "SpaceEmails",
                columns: new[] { "SpaceId", "ExternalMessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SpaceEmails_SpaceId_ReceivedAt",
                table: "SpaceEmails",
                columns: new[] { "SpaceId", "ReceivedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SpaceEmails");
        }
    }
}
