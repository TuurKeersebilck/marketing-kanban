using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketArchivedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedAt",
                table: "Tickets",
                type: "timestamp with time zone",
                nullable: true);

            // Tickets archived before this column: their latest Archived activity, else their last change.
            migrationBuilder.Sql("""
                UPDATE "Tickets" t SET "ArchivedAt" = COALESCE(
                    (SELECT max(a."CreatedAt") FROM "TicketActivity" a WHERE a."TicketId" = t."Id" AND a."Type" = 'Archived'),
                    t."UpdatedAt")
                WHERE t."IsArchived";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_BoardId_ArchivedAt",
                table: "Tickets",
                columns: new[] { "BoardId", "ArchivedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_BoardId_ArchivedAt",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                table: "Tickets");
        }
    }
}
