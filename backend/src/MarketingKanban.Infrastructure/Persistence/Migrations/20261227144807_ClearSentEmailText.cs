using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mail loses its text once it is sent (#233). What was sent before the update still has it, with links in it that may
    /// still work.
    /// </summary>
    public partial class ClearSentEmailText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE "EmailMessages" SET "HtmlBody" = '', "TextBody" = '' WHERE "Status" <> 'Pending';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The text is gone, and nothing reads it.
        }
    }
}
