using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetIAM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationDomainDepth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "eiam_app_account",
                columns: table => new
                {
                    id_ = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    app_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    external_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    enabled_ = table.Column<bool>(type: "boolean", nullable: false),
                    create_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    create_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    update_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    update_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    remark_ = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eiam_app_account", x => x.id_);
                });

            migrationBuilder.CreateTable(
                name: "eiam_app_certificate",
                columns: table => new
                {
                    id_ = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    app_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name_ = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    certificate_pem = table.Column<string>(type: "text", nullable: false),
                    private_key_pem = table.Column<string>(type: "text", nullable: true),
                    thumbprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    not_before = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    not_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    create_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    create_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    update_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    update_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    remark_ = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eiam_app_certificate", x => x.id_);
                });

            migrationBuilder.CreateTable(
                name: "eiam_app_group",
                columns: table => new
                {
                    id_ = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    code_ = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name_ = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    parent_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    description_ = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    create_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    create_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    update_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    update_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    remark_ = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eiam_app_group", x => x.id_);
                });

            migrationBuilder.CreateTable(
                name: "eiam_app_sso_config",
                columns: table => new
                {
                    id_ = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    app_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sso_mode = table.Column<int>(type: "integer", nullable: false),
                    config_ = table.Column<string>(type: "jsonb", nullable: false),
                    enabled_ = table.Column<bool>(type: "boolean", nullable: false),
                    create_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    create_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    update_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    update_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    remark_ = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eiam_app_sso_config", x => x.id_);
                });

            migrationBuilder.CreateIndex(
                name: "IX_eiam_app_account_tenant_id_app_id_external_user_id",
                table: "eiam_app_account",
                columns: new[] { "tenant_id", "app_id", "external_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_eiam_app_account_tenant_id_user_id",
                table: "eiam_app_account",
                columns: new[] { "tenant_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_eiam_app_certificate_tenant_id_app_id_name_",
                table: "eiam_app_certificate",
                columns: new[] { "tenant_id", "app_id", "name_" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_eiam_app_group_tenant_id_code_",
                table: "eiam_app_group",
                columns: new[] { "tenant_id", "code_" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_eiam_app_sso_config_tenant_id_app_id_sso_mode",
                table: "eiam_app_sso_config",
                columns: new[] { "tenant_id", "app_id", "sso_mode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "eiam_app_account");

            migrationBuilder.DropTable(
                name: "eiam_app_certificate");

            migrationBuilder.DropTable(
                name: "eiam_app_group");

            migrationBuilder.DropTable(
                name: "eiam_app_sso_config");
        }
    }
}
