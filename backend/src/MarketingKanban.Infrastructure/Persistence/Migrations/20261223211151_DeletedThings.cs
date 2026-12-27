using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeletedThings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Labels_BoardId_NormalizedName",
                table: "Labels");

            migrationBuilder.DropIndex(
                name: "IX_DescriptionTemplates_BoardId_NormalizedName",
                table: "DescriptionTemplates");

            migrationBuilder.DropIndex(
                name: "IX_CustomFields_BoardId_NormalizedName",
                table: "CustomFields");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Tickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "RecurringTasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Labels",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "DescriptionTemplates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "CustomFields",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Comments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Attachments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Deletions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BoardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedById = table.Column<Guid>(type: "uuid", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Deletions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Deletions_Boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "Boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Deletions_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Deletions_Users_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Deletions_Users_DeletedById",
                        column: x => x.DeletedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Labels_BoardId_NormalizedName",
                table: "Labels",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DescriptionTemplates_BoardId_NormalizedName",
                table: "DescriptionTemplates",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_BoardId_NormalizedName",
                table: "CustomFields",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_AuthorId",
                table: "Deletions",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_BoardId_DeletedAt",
                table: "Deletions",
                columns: new[] { "BoardId", "DeletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_DeletedAt",
                table: "Deletions",
                column: "DeletedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_DeletedById",
                table: "Deletions",
                column: "DeletedById");

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_ItemId",
                table: "Deletions",
                column: "ItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_TicketId",
                table: "Deletions",
                column: "TicketId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Deletions");

            // Without the column these would show up again. Their files are left to the daily sweep.
            foreach (var table in new[] { "Attachments", "Comments", "Tickets", "RecurringTasks", "Labels", "DescriptionTemplates", "CustomFields" })
                migrationBuilder.Sql($"""DELETE FROM "{table}" WHERE "DeletedAt" IS NOT NULL;""");

            migrationBuilder.DropIndex(
                name: "IX_Labels_BoardId_NormalizedName",
                table: "Labels");

            migrationBuilder.DropIndex(
                name: "IX_DescriptionTemplates_BoardId_NormalizedName",
                table: "DescriptionTemplates");

            migrationBuilder.DropIndex(
                name: "IX_CustomFields_BoardId_NormalizedName",
                table: "CustomFields");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "RecurringTasks");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Labels");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "DescriptionTemplates");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "CustomFields");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Attachments");

            migrationBuilder.CreateIndex(
                name: "IX_Labels_BoardId_NormalizedName",
                table: "Labels",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DescriptionTemplates_BoardId_NormalizedName",
                table: "DescriptionTemplates",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_BoardId_NormalizedName",
                table: "CustomFields",
                columns: new[] { "BoardId", "NormalizedName" },
                unique: true);
        }
    }
}
