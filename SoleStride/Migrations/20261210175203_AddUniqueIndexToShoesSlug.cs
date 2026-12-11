using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SoleStride.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueIndexToShoesSlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Shoes",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Shoes_Slug",
                table: "Shoes",
                column: "Slug",
                unique: true,
                filter: "[Slug] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Shoes_Slug",
                table: "Shoes");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Shoes");
        }
    }
}
