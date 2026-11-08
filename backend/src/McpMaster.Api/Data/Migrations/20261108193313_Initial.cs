using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace McpMaster.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "api_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    base_url = table.Column<string>(type: "text", nullable: false),
                    spec_url = table.Column<string>(type: "text", nullable: true),
                    credential_header_name = table.Column<string>(type: "text", nullable: true),
                    credential_value_protected = table.Column<string>(type: "text", nullable: true),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_imported_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_sources", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "data_protection_keys",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    friendly_name = table.Column<string>(type: "text", nullable: true),
                    xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_data_protection_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mcp_servers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    instructions = table.Column<string>(type: "text", nullable: true),
                    token_hash = table.Column<string>(type: "text", nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mcp_servers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "api_operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    api_source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_key = table.Column<string>(type: "text", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    path_template = table.Column<string>(type: "text", nullable: false),
                    imported_name = table.Column<string>(type: "text", nullable: false),
                    imported_description = table.Column<string>(type: "text", nullable: true),
                    input_schema_json = table.Column<string>(type: "text", nullable: false),
                    bindings_json = table.Column<string>(type: "text", nullable: false),
                    custom_name = table.Column<string>(type: "text", nullable: true),
                    custom_description = table.Column<string>(type: "text", nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    removed_from_spec = table.Column<bool>(type: "boolean", nullable: false),
                    unsupported_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_operations", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_operations_api_sources_api_source_id",
                        column: x => x.api_source_id,
                        principalTable: "api_sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tool_call_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    mcp_server_id = table.Column<Guid>(type: "uuid", nullable: true),
                    server_slug = table.Column<string>(type: "text", nullable: false),
                    tool_name = table.Column<string>(type: "text", nullable: false),
                    arguments_json = table.Column<string>(type: "text", nullable: false),
                    http_method = table.Column<string>(type: "text", nullable: true),
                    url = table.Column<string>(type: "text", nullable: true),
                    status_code = table.Column<int>(type: "integer", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    is_error = table.Column<bool>(type: "boolean", nullable: false),
                    response_excerpt = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tool_call_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_tool_call_logs_mcp_servers_mcp_server_id",
                        column: x => x.mcp_server_id,
                        principalTable: "mcp_servers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "mcp_server_operations",
                columns: table => new
                {
                    mcp_server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    api_operation_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mcp_server_operations", x => new { x.mcp_server_id, x.api_operation_id });
                    table.ForeignKey(
                        name: "fk_mcp_server_operations_api_operations_api_operation_id",
                        column: x => x.api_operation_id,
                        principalTable: "api_operations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_mcp_server_operations_mcp_servers_mcp_server_id",
                        column: x => x.mcp_server_id,
                        principalTable: "mcp_servers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_api_operations_api_source_id_operation_key",
                table: "api_operations",
                columns: new[] { "api_source_id", "operation_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mcp_server_operations_api_operation_id",
                table: "mcp_server_operations",
                column: "api_operation_id");

            migrationBuilder.CreateIndex(
                name: "ix_mcp_servers_slug",
                table: "mcp_servers",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tool_call_logs_at",
                table: "tool_call_logs",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_tool_call_logs_mcp_server_id_at",
                table: "tool_call_logs",
                columns: new[] { "mcp_server_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "data_protection_keys");

            migrationBuilder.DropTable(
                name: "mcp_server_operations");

            migrationBuilder.DropTable(
                name: "tool_call_logs");

            migrationBuilder.DropTable(
                name: "api_operations");

            migrationBuilder.DropTable(
                name: "mcp_servers");

            migrationBuilder.DropTable(
                name: "api_sources");
        }
    }
}
