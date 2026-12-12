using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketChecklistCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ChecklistDone",
                table: "Tickets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ChecklistTotal",
                table: "Tickets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Existing descriptions: the same count as DescriptionSanitizer.Checklist (every
            // li[data-type=taskItem], nested ones too), on the sanitized HTML, attributes in either order.
            migrationBuilder.Sql("""
                UPDATE "Tickets" SET
                    "ChecklistTotal" = regexp_count("Description", '<li\y[^>]*data-type="taskItem"'),
                    "ChecklistDone" = regexp_count("Description", '<li\y(?=[^>]*data-type="taskItem")(?=[^>]*data-checked="true")')
                WHERE "Description" LIKE '%taskItem%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ChecklistDone",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "ChecklistTotal",
                table: "Tickets");
        }
    }
}
