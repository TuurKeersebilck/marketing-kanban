using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OneInvitePerPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Invites_Boards_BoardId",
                table: "Invites");

            migrationBuilder.DropIndex(
                name: "IX_Invites_BoardId",
                table: "Invites");

            migrationBuilder.DropIndex(
                name: "IX_Invites_NormalizedEmail_BoardId",
                table: "Invites");

            migrationBuilder.AddColumn<bool>(
                name: "ByWorkspaceAdmin",
                table: "Invites",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "WorkspaceRole",
                table: "Invites",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Member");

            migrationBuilder.CreateTable(
                name: "InviteBoards",
                columns: table => new
                {
                    InviteId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InviteBoards", x => new { x.InviteId, x.BoardId });
                    table.ForeignKey(
                        name: "FK_InviteBoards_Boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "Boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InviteBoards_Invites_InviteId",
                        column: x => x.InviteId,
                        principalTable: "Invites",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Until now someone could have an open invite per board; from here on there is one per person, with a list of
            // boards. The newest one that still works takes over the boards of the others, and its link stays valid.
            // Expired invites only count when the person has nothing else: what they gave is over.
            const string keepers = """
                SELECT DISTINCT ON ("NormalizedEmail") "Id", "NormalizedEmail" FROM "Invites"
                WHERE "AcceptedAt" IS NULL ORDER BY "NormalizedEmail", "ExpiresAt" DESC, "CreatedAt" DESC, "Id"
                """;
            migrationBuilder.Sql("""
                DELETE FROM "Invites" i WHERE i."AcceptedAt" IS NULL AND i."ExpiresAt" <= now() AND EXISTS (
                    SELECT 1 FROM "Invites" o WHERE o."NormalizedEmail" = i."NormalizedEmail" AND o."AcceptedAt" IS NULL AND o."ExpiresAt" > now());
                """);
            migrationBuilder.Sql($"""
                INSERT INTO "InviteBoards" ("InviteId", "BoardId", "Role")
                SELECT k."Id", i."BoardId", i."BoardRole" FROM "Invites" i JOIN ({keepers}) k ON k."NormalizedEmail" = i."NormalizedEmail"
                WHERE i."AcceptedAt" IS NULL AND i."BoardId" IS NOT NULL;
                """);
            migrationBuilder.Sql($"""
                UPDATE "Invites" i SET "ByWorkspaceAdmin" = TRUE FROM ({keepers}) k
                WHERE k."Id" = i."Id" AND EXISTS (
                    SELECT 1 FROM "Invites" o WHERE o."NormalizedEmail" = i."NormalizedEmail" AND o."AcceptedAt" IS NULL AND o."BoardId" IS NULL);
                """);
            migrationBuilder.Sql($"""
                DELETE FROM "Invites" WHERE "AcceptedAt" IS NULL AND "Id" NOT IN (SELECT "Id" FROM ({keepers}) k);
                """);
            // Accepted ones are history: each keeps its own board.
            migrationBuilder.Sql("""
                INSERT INTO "InviteBoards" ("InviteId", "BoardId", "Role")
                SELECT "Id", "BoardId", "BoardRole" FROM "Invites" WHERE "AcceptedAt" IS NOT NULL AND "BoardId" IS NOT NULL;
                UPDATE "Invites" SET "ByWorkspaceAdmin" = TRUE WHERE "AcceptedAt" IS NOT NULL AND "BoardId" IS NULL;
                """);

            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "Invites");

            migrationBuilder.DropColumn(
                name: "BoardRole",
                table: "Invites");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_NormalizedEmail",
                table: "Invites",
                column: "NormalizedEmail",
                unique: true,
                filter: "\"AcceptedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InviteBoards_BoardId",
                table: "InviteBoards",
                column: "BoardId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invites_NormalizedEmail",
                table: "Invites");

            migrationBuilder.DropColumn(
                name: "ByWorkspaceAdmin",
                table: "Invites");

            migrationBuilder.DropColumn(
                name: "WorkspaceRole",
                table: "Invites");

            migrationBuilder.AddColumn<Guid>(
                name: "BoardId",
                table: "Invites",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BoardRole",
                table: "Invites",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // The old shape holds one board and no role: the first board is kept, the rest is lost.
            migrationBuilder.Sql("""
                UPDATE "Invites" i SET "BoardId" = b."BoardId", "BoardRole" = b."Role"
                FROM (SELECT DISTINCT ON ("InviteId") * FROM "InviteBoards" ORDER BY "InviteId", "BoardId") b WHERE b."InviteId" = i."Id";
                """);

            migrationBuilder.DropTable(
                name: "InviteBoards");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_BoardId",
                table: "Invites",
                column: "BoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_NormalizedEmail_BoardId",
                table: "Invites",
                columns: new[] { "NormalizedEmail", "BoardId" },
                unique: true,
                filter: "\"AcceptedAt\" IS NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddForeignKey(
                name: "FK_Invites_Boards_BoardId",
                table: "Invites",
                column: "BoardId",
                principalTable: "Boards",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
