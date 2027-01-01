using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrainMemo.AI.Infrastructure.Migrations
{
    public partial class AddAiModerationScanLog : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_moderation_scan_log",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source_event_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    scan_type = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    target_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    target_course_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    target_owner_user_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    content_snapshot = table.Column<string>(type: "text", nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, defaultValue: "PENDING", collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    model_name = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false, defaultValue: "PhoBERT", collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    model_version = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    recommended_action = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    predicted_label = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    trigger_layer = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    score = table.Column<decimal>(type: "decimal(5,4)", precision: 5, scale: 4, nullable: true),
                    attitude_flag = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    toxic_attitude_score = table.Column<decimal>(type: "decimal(5,4)", precision: 5, scale: 4, nullable: true),
                    sentiment = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ai_reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    flagged = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    moderation_report_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    attempt_count = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    next_retry_at = table.Column<DateTimeOffset>(type: "datetime(3)", precision: 3, nullable: true),
                    failure_kind = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    error_message = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    scanned_at = table.Column<DateTimeOffset>(type: "datetime(3)", precision: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetime(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_moderation_scan_log", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateIndex(
                name: "uk_ai_scan_source_event",
                table: "ai_moderation_scan_log",
                column: "source_event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ai_scan_target",
                table: "ai_moderation_scan_log",
                columns: new[] { "scan_type", "target_id", "scanned_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_scan_flagged",
                table: "ai_moderation_scan_log",
                columns: new[] { "flagged", "moderation_report_id", "scanned_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_scan_course",
                table: "ai_moderation_scan_log",
                column: "target_course_id");

            migrationBuilder.CreateIndex(
                name: "ix_ai_scan_retry",
                table: "ai_moderation_scan_log",
                columns: new[] { "status", "next_retry_at" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ai_moderation_scan_log");
        }
    }
}
