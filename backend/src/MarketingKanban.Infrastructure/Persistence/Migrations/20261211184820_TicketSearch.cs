using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.AddColumn<string>(
                name: "DescriptionText",
                table: "Tickets",
                type: "text",
                nullable: true);

            // Existing descriptions: the text the app extracts (DescriptionSanitizer.PlainText), done in SQL here.
            // Block ends become spaces, tags go, the entities the sanitizer writes are decoded.
            migrationBuilder.Sql("""
                UPDATE "Tickets" SET "DescriptionText" = NULLIF(btrim(regexp_replace(
                    replace(replace(replace(replace(replace(replace(
                        regexp_replace(regexp_replace("Description", '</(p|h[1-6]|li|pre|blockquote|div)>|<(br|hr)\s*/?>', ' ', 'gi'), '<[^>]*>', '', 'g'),
                        '&nbsp;', ' '), '&lt;', '<'), '&gt;', '>'), '&quot;', '"'), '&#39;', ''''), '&amp;', '&'),
                    '\s+', ' ', 'g')), '')
                WHERE "Description" IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_DescriptionText",
                table: "Tickets",
                column: "DescriptionText")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_Title",
                table: "Tickets",
                column: "Title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_DescriptionText",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_Title",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DescriptionText",
                table: "Tickets");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
