using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrainMemo.Discovery.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "dsc_course_activity_fact",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    course_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    activity_type = table.Column<string>(type: "enum('ENROLLMENT_NEW','REVIEW_NEW','NOMINATION_NEW','NOMINATION_WITHDRAWN')", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    user_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    source_event_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "datetime(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dsc_course_activity_fact", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "dsc_course_entry",
                columns: table => new
                {
                    course_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    owner_user_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    owner_display_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    description = table.Column<string>(type: "text", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    cover_storage_key = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    access_mode = table.Column<string>(type: "enum('PUBLIC','PRIVATE')", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    course_status = table.Column<string>(type: "enum('UPDATING','COMPLETED','PAUSED')", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    tag_list = table.Column<string>(type: "json", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    learner_count = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u),
                    review_count = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u),
                    avg_rating = table.Column<decimal>(type: "decimal(3,2)", nullable: true),
                    nomination_count = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u),
                    comment_count = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u),
                    published_chapter_count = table.Column<uint>(type: "int unsigned", nullable: false, defaultValue: 0u),
                    last_updated_at = table.Column<DateTimeOffset>(type: "datetime(3)", nullable: false),
                    first_published_at = table.Column<DateTimeOffset>(type: "datetime(3)", nullable: true),
                    source_revision = table.Column<uint>(type: "int unsigned", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "datetime(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dsc_course_entry", x => x.course_id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "dsc_search_history",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    user_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    query_text = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at = table.Column<DateTimeOffset>(type: "datetime(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dsc_search_history", x => x.id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_fact_course_type_time",
                table: "dsc_course_activity_fact",
                columns: new[] { "course_id", "activity_type", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dsc_fact_type_time",
                table: "dsc_course_activity_fact",
                columns: new[] { "activity_type", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "uk_dsc_fact_source_event",
                table: "dsc_course_activity_fact",
                column: "source_event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_comment_count",
                table: "dsc_course_entry",
                column: "comment_count");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_first_published",
                table: "dsc_course_entry",
                column: "first_published_at");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_home",
                table: "dsc_course_entry",
                columns: new[] { "access_mode", "course_status", "last_updated_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_last_updated",
                table: "dsc_course_entry",
                column: "last_updated_at");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_learner_count",
                table: "dsc_course_entry",
                column: "learner_count");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_nomination_count",
                table: "dsc_course_entry",
                column: "nomination_count");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_review_count",
                table: "dsc_course_entry",
                column: "review_count");

            migrationBuilder.CreateIndex(
                name: "ix_dsc_entry_search",
                table: "dsc_course_entry",
                columns: new[] { "name", "owner_display_name" });

            migrationBuilder.CreateIndex(
                name: "ix_dsc_search_history_user",
                table: "dsc_search_history",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dsc_course_activity_fact");

            migrationBuilder.DropTable(
                name: "dsc_course_entry");

            migrationBuilder.DropTable(
                name: "dsc_search_history");
        }
    }
}
