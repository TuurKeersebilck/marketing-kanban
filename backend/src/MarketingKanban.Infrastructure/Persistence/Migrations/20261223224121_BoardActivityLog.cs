using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BoardActivityLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BoardId",
                table: "TicketActivity",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "FromBoardChange",
                table: "TicketActivity",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ActivityId",
                table: "Deletions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "BoardActivity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Step = table.Column<int>(type: "integer", nullable: false),
                    BoardId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Subject = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Detail = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Name = table.Column<string>(type: "text", nullable: false),
                    TicketNumber = table.Column<int>(type: "integer", nullable: true),
                    OldValue = table.Column<string>(type: "text", nullable: true),
                    NewValue = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BoardActivity", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BoardActivity_Boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "Boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BoardActivity_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // The history there is gets its board. Before the indexes and the foreign key: faster, and those need it.
            migrationBuilder.Sql("""
                UPDATE "TicketActivity" a SET "BoardId" = t."BoardId" FROM "Tickets" t WHERE t."Id" = a."TicketId";
                """);
            // What is deleted now points to the line that says so: a ticket, comment or file has one in the ticket's history,
            // the rest gets one here.
            migrationBuilder.Sql("""
                UPDATE "Deletions" SET "ActivityId" = gen_random_uuid();
                UPDATE "Deletions" d SET "ActivityId" = a."Id" FROM "TicketActivity" a
                WHERE a."TicketId" = d."TicketId" AND a."CreatedAt" = d."DeletedAt" AND a."ActorId" = d."DeletedById"
                    AND a."Type" = CASE d."Kind" WHEN 'Ticket' THEN 'Deleted' WHEN 'Comment' THEN 'CommentDeleted' WHEN 'Attachment' THEN 'AttachmentRemoved' END;
                INSERT INTO "BoardActivity" ("Id", "Step", "BoardId", "ActorId", "Subject", "Action", "Name", "CreatedAt")
                SELECT "ActivityId", 0, "BoardId", "DeletedById", "Kind", 'Deleted', "Name", "DeletedAt" FROM "Deletions"
                WHERE "Kind" IN ('Label', 'Field', 'Template', 'RecurringTicket');
                UPDATE "TicketActivity" a SET "FromBoardChange" = true FROM "Deletions" d
                WHERE d."Kind" = 'Label' AND a."BoardId" = d."BoardId" AND a."Type" = 'LabelRemoved' AND a."CreatedAt" = d."DeletedAt"
                    AND a."ActorId" = d."DeletedById";
                """);
            // Only there to add the columns: from now on one without a board is refused.
            migrationBuilder.Sql("""
                ALTER TABLE "TicketActivity" ALTER COLUMN "BoardId" DROP DEFAULT;
                ALTER TABLE "Deletions" ALTER COLUMN "ActivityId" DROP DEFAULT;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TicketActivity_BoardId_ActorId_CreatedAt",
                table: "TicketActivity",
                columns: new[] { "BoardId", "ActorId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketActivity_BoardId_CreatedAt",
                table: "TicketActivity",
                columns: new[] { "BoardId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BoardActivity_ActorId",
                table: "BoardActivity",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_BoardActivity_BoardId_CreatedAt",
                table: "BoardActivity",
                columns: new[] { "BoardId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_TicketActivity_Boards_BoardId",
                table: "TicketActivity",
                column: "BoardId",
                principalTable: "Boards",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TicketActivity_Boards_BoardId",
                table: "TicketActivity");

            migrationBuilder.DropTable(
                name: "BoardActivity");

            migrationBuilder.DropIndex(
                name: "IX_TicketActivity_BoardId_ActorId_CreatedAt",
                table: "TicketActivity");

            migrationBuilder.DropIndex(
                name: "IX_TicketActivity_BoardId_CreatedAt",
                table: "TicketActivity");

            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "TicketActivity");

            migrationBuilder.DropColumn(
                name: "FromBoardChange",
                table: "TicketActivity");

            migrationBuilder.DropColumn(
                name: "ActivityId",
                table: "Deletions");
        }
    }
}
