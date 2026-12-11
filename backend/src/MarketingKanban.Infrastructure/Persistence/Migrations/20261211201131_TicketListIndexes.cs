using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Tickets_BoardId_IsArchived",
                table: "Tickets",
                columns: new[] { "BoardId", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_DueDate_Open",
                table: "Tickets",
                column: "DueDate",
                filter: "NOT \"IsArchived\" AND \"CompletedAt\" IS NULL AND \"DueDate\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_BoardId_IsArchived",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_DueDate_Open",
                table: "Tickets");
        }
    }
}
