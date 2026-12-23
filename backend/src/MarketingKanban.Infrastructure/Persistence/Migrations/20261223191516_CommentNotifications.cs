using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MarketingKanban.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CommentNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CommentId",
                table: "PendingNotifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommentId",
                table: "InboxItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingNotifications_CommentId",
                table: "PendingNotifications",
                column: "CommentId",
                filter: "\"CommentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InboxItems_CommentId",
                table: "InboxItems",
                column: "CommentId",
                filter: "\"CommentId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_InboxItems_Comments_CommentId",
                table: "InboxItems",
                column: "CommentId",
                principalTable: "Comments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PendingNotifications_Comments_CommentId",
                table: "PendingNotifications",
                column: "CommentId",
                principalTable: "Comments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InboxItems_Comments_CommentId",
                table: "InboxItems");

            migrationBuilder.DropForeignKey(
                name: "FK_PendingNotifications_Comments_CommentId",
                table: "PendingNotifications");

            migrationBuilder.DropIndex(
                name: "IX_PendingNotifications_CommentId",
                table: "PendingNotifications");

            migrationBuilder.DropIndex(
                name: "IX_InboxItems_CommentId",
                table: "InboxItems");

            migrationBuilder.DropColumn(
                name: "CommentId",
                table: "PendingNotifications");

            migrationBuilder.DropColumn(
                name: "CommentId",
                table: "InboxItems");
        }
    }
}
