using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using StoryTime.Infrastructure.Persistence;

#nullable disable

namespace StoryTime.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Related to #56 / #72. Removes duplicate Active family memberships, then makes them impossible.
    /// </summary>
    [DbContext(typeof(StoryTimeDbContext))]
    [Migration("20260909120000_FamilyMembershipActiveUnique")]
    public class FamilyMembershipActiveUnique : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Data first: the unique index cannot be built while duplicate Active rows exist.
            migrationBuilder.Sql(FamilyMembershipIndexes.DedupeActiveSql);

            migrationBuilder.CreateIndex(
                name: FamilyMembershipIndexes.ActiveUnique,
                table: "FamilyMemberships",
                columns: new[] { "FamilyArchiveId", "UserId" },
                unique: true,
                filter: FamilyMembershipIndexes.ActiveUniqueFilter);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Deleted duplicate rows are not restored; they carried no data the survivor lacks.
            migrationBuilder.DropIndex(
                name: FamilyMembershipIndexes.ActiveUnique,
                table: "FamilyMemberships");
        }
    }
}
