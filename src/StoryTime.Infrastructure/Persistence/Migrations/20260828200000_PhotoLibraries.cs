using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20260828200000_PhotoLibraries")]
    public class PhotoLibraries : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StorageKey",
                table: "MediaAssets",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PhotoLibraryConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ArchiveId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    BaseUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Secret = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DisplayHint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastTestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastTestOk = table.Column<bool>(type: "boolean", nullable: true),
                    StatusNote = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    ExternalSessionId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoLibraryConnections", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PhotoLibraryConnections_ArchiveId_Provider",
                table: "PhotoLibraryConnections",
                columns: new[] { "ArchiveId", "Provider" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "PhotoLibraryConnections");
            migrationBuilder.DropColumn(name: "StorageKey", table: "MediaAssets");
        }
    }
}
