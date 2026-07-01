using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthStarter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSecureNotesKeysetIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_secure_notes_OwnerId",
                table: "secure_notes");

            migrationBuilder.CreateIndex(
                name: "IX_secure_notes_OwnerId_CreatedAt_Id",
                table: "secure_notes",
                columns: new[] { "OwnerId", "CreatedAt", "Id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_secure_notes_OwnerId_CreatedAt_Id",
                table: "secure_notes");

            migrationBuilder.CreateIndex(
                name: "IX_secure_notes_OwnerId",
                table: "secure_notes",
                column: "OwnerId");
        }
    }
}
