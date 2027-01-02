using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gandrius.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordingLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recording_lists",
                schema: "course",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    by = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    credits = table.Column<int>(type: "integer", nullable: false),
                    run = table.Column<Guid>(type: "uuid", nullable: true),
                    run_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    stop_by = table.Column<Guid>(type: "uuid", nullable: true),
                    stop_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_because = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_lists", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "recording_list_lines",
                schema: "course",
                columns: table => new
                {
                    list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    voice = table.Column<string>(type: "text", nullable: false),
                    way = table.Column<string>(type: "text", nullable: false),
                    reads = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    meaning = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_list_lines", x => new { x.list_id, x.number });
                    table.ForeignKey(
                        name: "fk_recording_list_lines_recording_lists_list_id",
                        column: x => x.list_id,
                        principalSchema: "course",
                        principalTable: "recording_lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recording_list_lines_order_id",
                schema: "course",
                table: "recording_list_lines",
                column: "order_id",
                unique: true);

            // Lists are made one after the other, so only one can be without an end.
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ix_recording_lists_unfinished ON course.recording_lists ((ended_at IS NULL))
                    WHERE ended_at IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recording_list_lines",
                schema: "course");

            migrationBuilder.DropTable(
                name: "recording_lists",
                schema: "course");
        }
    }
}
