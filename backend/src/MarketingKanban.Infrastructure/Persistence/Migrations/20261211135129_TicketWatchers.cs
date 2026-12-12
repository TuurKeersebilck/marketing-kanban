using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketWatchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TicketWatchers",
                columns: table => new
                {
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketWatchers", x => new { x.TicketId, x.UserId });
                    table.ForeignKey(
                        name: "FK_TicketWatchers_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TicketWatchers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TicketWatchers_UserId",
                table: "TicketWatchers",
                column: "UserId");

            // Existing tickets: their creators and assignees watch them, as new ones do (#27), when they can
            // still see the board (a member, or a Workspace Admin). Assignees always can: leaving unassigns.
            migrationBuilder.Sql("""
                INSERT INTO "TicketWatchers" ("TicketId", "UserId", "AddedAt")
                SELECT t."Id", t."CreatedById", now()
                FROM "Tickets" t JOIN "Users" u ON u."Id" = t."CreatedById"
                WHERE u."WorkspaceRole" = 'Admin'
                   OR EXISTS (SELECT 1 FROM "BoardMembers" m WHERE m."BoardId" = t."BoardId" AND m."UserId" = u."Id")
                UNION
                SELECT a."TicketId", a."UserId", now() FROM "TicketAssignees" a
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TicketWatchers");
        }
    }
}
