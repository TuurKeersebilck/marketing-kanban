using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <summary>Someone who left can be erased (#240): the history keeps whose name is in a line, to find it again.</summary>
    public partial class EraseUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ErasedAt",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "NewPersonId",
                table: "TicketActivity",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OldPersonId",
                table: "TicketActivity",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "NewPeople",
                table: "BoardActivity",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]");

            migrationBuilder.AddColumn<List<Guid>>(
                name: "OldPeople",
                table: "BoardActivity",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]");

            migrationBuilder.AddColumn<Guid>(
                name: "PersonId",
                table: "BoardActivity",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Erased",
                table: "Users",
                sql: "\"ErasedAt\" IS NULL OR \"IsDisabled\"");

            // Whose name older lines have, as far as that can be told: only one account is called that now, and it existed when
            // the line was written. Not certain: someone else can have had the name before a rename. The others (two people with
            // one name, someone who has another name by now) stay without; erasing someone then goes by the name.
            const string people = """WITH people AS (SELECT "DisplayName" AS name, (array_agg("Id"))[1] AS id, min("CreatedAt") AS since FROM "Users" GROUP BY "DisplayName" HAVING count(*) = 1)""";
            migrationBuilder.Sql($"""
                {people} UPDATE "TicketActivity" a SET "OldPersonId" = p.id FROM people p
                WHERE a."OldValue" = p.name AND a."CreatedAt" >= p.since AND a."Type" IN ('AssigneeRemoved', 'CommentDeleted', 'ReporterChanged');
                """);
            migrationBuilder.Sql($"""
                {people} UPDATE "TicketActivity" a SET "NewPersonId" = p.id FROM people p
                WHERE a."NewValue" = p.name AND a."CreatedAt" >= p.since AND a."Type" IN ('AssigneeAdded', 'CommentRestored', 'ReporterChanged');
                """);
            // Someone who joined or left did that themselves.
            migrationBuilder.Sql("""UPDATE "BoardActivity" SET "PersonId" = "ActorId" WHERE "Subject" = 'Member' AND "Action" IN ('Joined', 'Left');""");
            migrationBuilder.Sql($"""
                {people} UPDATE "BoardActivity" a SET "PersonId" = p.id FROM people p
                WHERE a."Name" = p.name AND a."CreatedAt" >= p.since AND a."Subject" = 'Member' AND a."PersonId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Erased",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ErasedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "NewPersonId",
                table: "TicketActivity");

            migrationBuilder.DropColumn(
                name: "OldPersonId",
                table: "TicketActivity");

            migrationBuilder.DropColumn(
                name: "NewPeople",
                table: "BoardActivity");

            migrationBuilder.DropColumn(
                name: "OldPeople",
                table: "BoardActivity");

            migrationBuilder.DropColumn(
                name: "PersonId",
                table: "BoardActivity");
        }
    }
}
