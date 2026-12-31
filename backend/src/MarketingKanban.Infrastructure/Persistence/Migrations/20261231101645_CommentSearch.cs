using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CommentSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BodyText",
                table: "Comments",
                type: "text",
                nullable: true);

            // Existing comments, deleted ones too (they can be put back): the text the app takes from them
            // (DescriptionSanitizer.PlainText), done in SQL here. A block's end becomes a space, tags go (a ">" inside one is always
            // stored as an entity), the entities the sanitizer writes are decoded, and spaces .NET knows and \s here doesn't count too.
            migrationBuilder.Sql("""
                UPDATE "Comments" SET "BodyText" = NULLIF(btrim(regexp_replace(
                    replace(replace(replace(replace(replace(replace(
                        regexp_replace(regexp_replace("Body", '</(p|h[1-6]|li|pre|blockquote|div)>|<(br|hr)\s*/?>', ' ', 'gi'), '<[^>]*>', '', 'g'),
                        '&nbsp;', ' '), '&lt;', '<'), '&gt;', '>'), '&quot;', '"'), '&#39;', ''''), '&amp;', '&'),
                    '[\s\u0085\u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000]+', ' ', 'g')), '');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_BodyText",
                table: "Comments",
                column: "BodyText")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Comments_BodyText",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "BodyText",
                table: "Comments");
        }
    }
}
