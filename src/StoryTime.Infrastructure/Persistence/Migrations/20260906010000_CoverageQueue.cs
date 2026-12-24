using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20260906010000_CoverageQueue")]
    public class CoverageQueue : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDeferred",
                table: "KnowledgeGaps",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReminderAt",
                table: "KnowledgeGaps",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReminderNotifiedAt",
                table: "KnowledgeGaps",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionKind",
                table: "KnowledgeGaps",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "KnowledgeGaps",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeGaps_ArchiveId_ReminderAt",
                table: "KnowledgeGaps",
                columns: new[] { "ArchiveId", "ReminderAt" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KnowledgeGaps_ArchiveId_ReminderAt",
                table: "KnowledgeGaps");

            migrationBuilder.DropColumn(name: "IsDeferred", table: "KnowledgeGaps");
            migrationBuilder.DropColumn(name: "ReminderAt", table: "KnowledgeGaps");
            migrationBuilder.DropColumn(name: "ReminderNotifiedAt", table: "KnowledgeGaps");
            migrationBuilder.DropColumn(name: "ResolutionKind", table: "KnowledgeGaps");
            migrationBuilder.DropColumn(name: "ResolutionNote", table: "KnowledgeGaps");
        }
    }
}
