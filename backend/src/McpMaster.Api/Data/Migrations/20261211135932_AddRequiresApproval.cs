using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace McpMaster.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRequiresApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "requires_approval",
                table: "api_operations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Os DELETE já importados passam a pedir autorização.
            migrationBuilder.Sql("UPDATE api_operations SET requires_approval = TRUE WHERE method = 'DELETE';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "requires_approval",
                table: "api_operations");
        }
    }
}
