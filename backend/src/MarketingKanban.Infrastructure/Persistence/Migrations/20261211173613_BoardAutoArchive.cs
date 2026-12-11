using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BoardAutoArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RestoredAt",
                table: "Tickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AutoArchiveDays",
                table: "Boards",
                type: "integer",
                nullable: true);

            // Tickets restored before this column existed: their latest restore, so auto-archive gives them
            // the full days too instead of re-archiving them at once on a long-ago CompletedAt.
            migrationBuilder.Sql("""
                UPDATE "Tickets" t SET "RestoredAt" = r.at
                FROM (SELECT "TicketId", max("CreatedAt") AS at FROM "TicketActivity" WHERE "Type" = 'Restored' GROUP BY "TicketId") r
                WHERE r."TicketId" = t."Id" AND NOT t."IsArchived";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RestoredAt",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "AutoArchiveDays",
                table: "Boards");
        }
    }
}
