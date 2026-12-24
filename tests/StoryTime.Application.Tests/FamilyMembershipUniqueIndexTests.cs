#pragma warning disable EF1002 // test-only: database name is a generated GUID, values are parameters
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using StoryTime.Domain.Entities;
using StoryTime.Infrastructure.Persistence;
using StoryTime.Infrastructure.Persistence.Migrations;

namespace StoryTime.Application.Tests;

/// <summary>
/// #72 (related to #56): the database must not allow two Active memberships for the same person in a family.
/// The in-memory provider ignores unique indexes, so these tests pin the model, the snapshot and the migration,
/// and an opt-in test runs the migration against a real PostgreSQL when STORYTIME_TEST_POSTGRES is set.
/// </summary>
public class FamilyMembershipUniqueIndexTests
{
    private static StoryTimeDbContext NpgsqlContext(string? database = null)
    {
        var cs = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("STORYTIME_TEST_POSTGRES") ?? "Host=localhost;Username=x;Password=x");
        if (database is not null) cs.Database = database;
        var options = new DbContextOptionsBuilder<StoryTimeDbContext>().UseNpgsql(cs.ConnectionString).Options;
        return new StoryTimeDbContext(options);
    }

    [Fact]
    public void Model_has_a_unique_filtered_index_on_active_family_user_pairs()
    {
        using var db = NpgsqlContext();
        var entity = db.Model.FindEntityType(typeof(FamilyMembership))!;

        var unique = entity.GetIndexes().Single(i => i.IsUnique);
        unique.Properties.Select(p => p.Name).Should().Equal("FamilyArchiveId", "UserId");
        unique.GetDatabaseName().Should().Be(FamilyMembershipIndexes.ActiveUnique);
        unique.GetFilter().Should().Be(FamilyMembershipIndexes.ActiveUniqueFilter);
        unique.GetFilter().Should().Contain("'Active'").And.Contain("<> ''",
            "Invited rows with an empty user id must stay outside the constraint");

        // The plain lookup index stays for Invited/other queries.
        entity.GetIndexes().Count(i => !i.IsUnique && i.GetDatabaseName() == FamilyMembershipIndexes.Lookup
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "FamilyArchiveId", "UserId" }))
            .Should().Be(1);
    }

    [Fact]
    public void Model_snapshot_matches_the_current_model()
    {
        using var db = NpgsqlContext();
        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;
        var designTime = db.GetService<IDesignTimeModel>().Model;
        var differ = db.GetService<IMigrationsModelDiffer>();

        var pending = differ.GetDifferences(
            db.GetService<IModelRuntimeInitializer>().Initialize(snapshot).GetRelationalModel(),
            designTime.GetRelationalModel());

        pending.Should().BeEmpty("a migration must exist for every model change (no pending model changes)");
    }

    [Fact]
    public void Migration_dedupes_active_rows_before_creating_the_unique_index()
    {
        var migration = new FamilyMembershipActiveUnique();
        var up = migration.UpOperations;

        var dedupeAt = up.ToList().FindIndex(o => o is SqlOperation s && s.Sql == FamilyMembershipIndexes.DedupeActiveSql);
        var indexAt = up.ToList().FindIndex(o => o is CreateIndexOperation);
        dedupeAt.Should().BeGreaterThanOrEqualTo(0);
        indexAt.Should().BeGreaterThan(dedupeAt, "the index cannot be built while duplicates exist");

        var index = (CreateIndexOperation)up[indexAt];
        index.Table.Should().Be("FamilyMemberships");
        index.IsUnique.Should().BeTrue();
        index.Name.Should().Be(FamilyMembershipIndexes.ActiveUnique);
        index.Columns.Should().Equal("FamilyArchiveId", "UserId");
        index.Filter.Should().Be(FamilyMembershipIndexes.ActiveUniqueFilter);

        migration.DownOperations.Should().ContainSingle(o => o is DropIndexOperation)
            .Which.As<DropIndexOperation>().Name.Should().Be(FamilyMembershipIndexes.ActiveUnique);
    }

    [Fact]
    public void Dedupe_sql_only_touches_active_rows_and_keeps_the_strongest_earliest_one()
    {
        var sql = FamilyMembershipIndexes.DedupeActiveSql;
        sql.Should().Contain("\"Status\" = 'Active'").And.Contain("\"UserId\" <> ''");
        sql.Should().Contain("PARTITION BY \"FamilyArchiveId\", \"UserId\"");
        sql.Should().Contain("rn > 1");
        sql.Should().Contain("WHEN 'Owner' THEN 0").And.Contain("COALESCE(\"AcceptedAt\", \"CreatedAt\")");
        sql.Should().NotContain("Invited");
    }

    [Fact]
    public async Task Migration_on_real_postgres_dedupes_then_enforces_uniqueness()
    {
        // Opt-in: needs a reachable PostgreSQL (e.g. STORYTIME_TEST_POSTGRES="Host=127.0.0.1;Port=54329;Username=postgres").
        if (Environment.GetEnvironmentVariable("STORYTIME_TEST_POSTGRES") is null) return;

        var database = "storytime_fm_" + Guid.NewGuid().ToString("N");
        await using (var db = NpgsqlContext("postgres"))
            await db.Database.ExecuteSqlRawAsync($"CREATE DATABASE \"{database}\"");
        try
        {
            await using var db = NpgsqlContext(database);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20260906023000_ElderModeAccessibility");

            var family = Guid.NewGuid();
            var otherFamily = Guid.NewGuid();
            var viewerFirst = Guid.NewGuid();
            var ownerLater = Guid.NewGuid();
            var invitedA = Guid.NewGuid();
            var invitedB = Guid.NewGuid();
            var otherFamilyRow = Guid.NewGuid();
            var loneActive = Guid.NewGuid();
            var emptyUser1 = Guid.NewGuid();
            var emptyUser2 = Guid.NewGuid();

            // elena: earlier Viewer row + later Owner row (Owner must win), plus a leftover Invited row.
            await Insert(db, viewerFirst, family, "elena", "Viewer", "Active", "2026-01-01");
            await Insert(db, ownerLater, family, "elena", "Owner", "Active", "2026-02-01");
            await Insert(db, invitedA, family, "elena", "Contributor", "Invited", "2026-03-01");
            // same user in another family is a different pair.
            await Insert(db, otherFamilyRow, otherFamily, "elena", "Viewer", "Active", "2026-01-01");
            await Insert(db, loneActive, family, "sam", "Contributor", "Active", "2026-01-05");
            // Invited rows with an empty user id may repeat.
            await Insert(db, emptyUser1, family, "", "Contributor", "Invited", "2026-01-06");
            await Insert(db, emptyUser2, family, "", "Contributor", "Invited", "2026-01-07");
            await Insert(db, invitedB, family, "sam", "Viewer", "Invited", "2026-01-08");

            await migrator.MigrateAsync();

            var left = await db.Database.SqlQueryRaw<Guid>(
                "SELECT \"Id\" AS \"Value\" FROM \"FamilyMemberships\"").ToListAsync();
            left.Should().BeEquivalentTo(new[] { ownerLater, invitedA, otherFamilyRow, loneActive, emptyUser1, emptyUser2, invitedB });
            left.Should().NotContain(viewerFirst);

            var act = async () => await Insert(db, Guid.NewGuid(), family, "sam", "Viewer", "Active", "2026-04-01");
            var ex = await act.Should().ThrowAsync<Exception>();
            ex.Which.ToString().Should().Contain(FamilyMembershipIndexes.ActiveUnique);

            // Invited duplicates and an Invited row beside an Active one are still allowed.
            await Insert(db, Guid.NewGuid(), family, "sam", "Viewer", "Invited", "2026-04-02");
            await Insert(db, Guid.NewGuid(), family, "", "Viewer", "Invited", "2026-04-03");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var db = NpgsqlContext("postgres");
            await db.Database.ExecuteSqlRawAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    private static Task<int> Insert(StoryTimeDbContext db, Guid id, Guid family, string user, string role, string status, string created) =>
        db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "FamilyMemberships"
                ("Id", "FamilyArchiveId", "UserId", "Role", "Status", "CreatedAt", "UpdatedAt", "AcceptedAt")
            VALUES ({0}, {1}, {2}, {3}, {4}, {5}::timestamptz, {5}::timestamptz, {6}::timestamptz)
            """,
            id, family, user, role, status, created, status == "Active" ? created : null!);
}
