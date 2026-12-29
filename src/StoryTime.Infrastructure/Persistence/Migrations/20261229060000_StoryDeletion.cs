using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20261229060000_StoryDeletion")]
    public class StoryDeletion : Migration
    {
        private static readonly string[] Tables = ["Memories", "Conversations", "ExtractedFacts", "Evidence", "StoryShares"];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
                migrationBuilder.AddColumn<DateTimeOffset>(
                    name: "DeletedAt",
                    table: table,
                    type: "timestamp with time zone",
                    nullable: true);

            migrationBuilder.CreateIndex(name: "IX_Memories_DeletedAt", table: "Memories", column: "DeletedAt");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Memories_DeletedAt", table: "Memories");
            foreach (var table in Tables)
                migrationBuilder.DropColumn(name: "DeletedAt", table: table);
        }
    }
}
