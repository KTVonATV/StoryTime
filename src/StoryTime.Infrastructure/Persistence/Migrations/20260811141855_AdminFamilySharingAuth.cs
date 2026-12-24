using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdminFamilySharingAuth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LinkedUserId",
                table: "People",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Archives",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "FamilyMemberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FamilyArchiveId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    InvitedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    InvitedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FamilyMemberships", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoryShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceArchiveId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceEntityType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetFamilyArchiveId = table.Column<Guid>(type: "uuid", nullable: false),
                    SharedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    SharedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TitleSnapshot = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    ExcerptSnapshot = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoryShares", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ValueJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    DefaultInterviewPass = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TtsVoice = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CognitiveSupportDefault = table.Column<bool>(type: "boolean", nullable: false),
                    EmailNotificationsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AiShareSuggestionsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_People_LinkedUserId",
                table: "People",
                column: "LinkedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Archives_OwnerUserId_Kind",
                table: "Archives",
                columns: new[] { "OwnerUserId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_FamilyMemberships_FamilyArchiveId_UserId",
                table: "FamilyMemberships",
                columns: new[] { "FamilyArchiveId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_FamilyMemberships_InvitedEmail",
                table: "FamilyMemberships",
                column: "InvitedEmail");

            migrationBuilder.CreateIndex(
                name: "IX_StoryShares_SourceArchiveId_SourceEntityType_SourceEntityId~",
                table: "StoryShares",
                columns: new[] { "SourceArchiveId", "SourceEntityType", "SourceEntityId", "TargetFamilyArchiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_StoryShares_TargetFamilyArchiveId",
                table: "StoryShares",
                column: "TargetFamilyArchiveId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemSettings_Key",
                table: "SystemSettings",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSettings_UserId",
                table: "UserSettings",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FamilyMemberships");

            migrationBuilder.DropTable(
                name: "StoryShares");

            migrationBuilder.DropTable(
                name: "SystemSettings");

            migrationBuilder.DropTable(
                name: "UserSettings");

            migrationBuilder.DropIndex(
                name: "IX_People_LinkedUserId",
                table: "People");

            migrationBuilder.DropIndex(
                name: "IX_Archives_OwnerUserId_Kind",
                table: "Archives");

            migrationBuilder.DropColumn(
                name: "LinkedUserId",
                table: "People");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Archives");
        }
    }
}
