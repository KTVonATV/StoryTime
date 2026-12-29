using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20261229050000_MemoryRecordings")]
    public class MemoryRecordings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Recordings",
                table: "Memories",
                type: "text",
                nullable: false,
                defaultValue: "[]");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Recordings", table: "Memories");
        }
    }
}
