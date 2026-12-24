using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20260903230000_FirstRunWizard")]
    public class FirstRunWizard : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FirstRunWizardCompleted",
                table: "Archives",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FirstRunTopicKeys",
                table: "Archives",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeedTopicKeys",
                table: "Conversations",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "FirstRunWizardCompleted", table: "Archives");
            migrationBuilder.DropColumn(name: "FirstRunTopicKeys", table: "Archives");
            migrationBuilder.DropColumn(name: "SeedTopicKeys", table: "Conversations");
        }
    }
}
