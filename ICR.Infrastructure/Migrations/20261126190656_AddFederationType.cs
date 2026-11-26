using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ICR.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFederationType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "federation",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Type",
                table: "federation");
        }
    }
}
