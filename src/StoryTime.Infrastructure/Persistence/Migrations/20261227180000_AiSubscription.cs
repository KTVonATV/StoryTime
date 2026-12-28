using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20261227180000_AiSubscription")]
    public class AiSubscription : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AiSubscribed",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AiTrialStartedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "AiSubscribed", table: "AspNetUsers");
            migrationBuilder.DropColumn(name: "AiTrialStartedAt", table: "AspNetUsers");
        }
    }
}
