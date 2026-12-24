using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Tests;

public class FirstRunWizardTests
{
    [Fact]
    public void Topic_questions_are_specific_events_not_a_questionnaire()
    {
        FirstRunTopics.Catalog.Should().HaveCountGreaterThanOrEqualTo(3);
        var questions = FirstRunTopics.QuestionsFor(["childhood", "family", "work"]);
        questions.Should().HaveCount(3);
        questions.Should().OnlyContain(q =>
            q.Contains("day", StringComparison.OrdinalIgnoreCase)
            || q.Contains("afternoon", StringComparison.OrdinalIgnoreCase)
            || q.Contains("happened", StringComparison.OrdinalIgnoreCase)
            || q.Contains("time you", StringComparison.OrdinalIgnoreCase));
        questions.Should().NotContain(q => q.Contains("whose voice", StringComparison.OrdinalIgnoreCase));
        FirstRunTopics.InterviewPath(["childhood", "family"]).Should()
            .Be("/interview?start=true&topics=childhood,family");
        FirstRunTopics.Normalize(["childhood", "nope", "family", "work", "school"]).Should()
            .Equal("childhood", "family", "work");
    }

    [Fact]
    public void Fallback_opening_uses_chosen_topics()
    {
        var question = AriaInterviewPrompt.FallbackQuestion("Seed", 0, false, null, ["moving"]);
        question.Should().Contain("moved house");
        AriaInterviewPrompt.SystemInstructions("Seed", false, ["family"])
            .Should().Contain("Family time");
    }

    [Fact]
    public async Task Empty_archive_needs_wizard_once()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var wizard = sp.GetRequiredService<FirstRunWizardService>();
        var people = sp.GetRequiredService<PersonService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Pat's Life", "Pat"));
        var status = await wizard.GetStatusAsync(archive.Id);
        status.Needed.Should().BeTrue();
        status.Populated.Should().BeFalse();

        var done = await wizard.CompleteAsync(archive.Id, new FirstRunCompleteRequest(
            "Jordan Lee",
            1952,
            "me",
            [new FirstRunFamilyMemberRequest("Nora", "parent"), new FirstRunFamilyMemberRequest("Sam", "friend")],
            ["childhood", "family", "work"]));

        done.Completed.Should().BeTrue();
        done.InterviewPath.Should().Be("/interview?start=true&topics=childhood,family,work");
        done.Topics.Should().Equal("childhood", "family", "work");

        var after = await wizard.GetStatusAsync(archive.Id);
        after.Needed.Should().BeFalse();
        after.Completed.Should().BeTrue();
        after.SubjectName.Should().Be("Jordan Lee");
        after.BirthYear.Should().Be(1952);
        after.ChosenTopics.Should().Equal("childhood", "family", "work");

        var updated = await archives.GetAsync(archive.Id);
        updated!.Name.Should().Be("Jordan Lee's Life");
        updated.SubjectDisplayName.Should().Be("Jordan Lee");

        var list = await people.ListAsync(archive.Id);
        list.Should().Contain(p => p.IsSubject && p.DisplayName == "Jordan Lee" && p.BirthLabel == "1952");
        list.Should().Contain(p => p.DisplayName == "Nora");
        list.Should().Contain(p => p.DisplayName == "Sam");

        var again = await wizard.CompleteAsync(archive.Id, new FirstRunCompleteRequest("Jordan Lee", Topics: ["school"]));
        (await wizard.GetStatusAsync(archive.Id)).Needed.Should().BeFalse();
        again.Completed.Should().BeTrue();
    }

    [Fact]
    public async Task Skip_completes_wizard_without_topics()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var wizard = sp.GetRequiredService<FirstRunWizardService>();

        var archive = await archives.CreateAsync("owner-2", new CreateArchiveRequest("Alex's Life", "Alex"));
        var skipped = await wizard.SkipAsync(archive.Id);
        skipped.InterviewPath.Should().Be("/interview?start=true");
        skipped.Nudge.Should().Contain("talk with Aria");
        (await wizard.GetStatusAsync(archive.Id)).Needed.Should().BeFalse();
        (await wizard.GetStatusAsync(archive.Id)).Completed.Should().BeTrue();
    }

    [Fact]
    public async Task Populated_archive_skips_wizard()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var memories = sp.GetRequiredService<MemoryService>();
        var wizard = sp.GetRequiredService<FirstRunWizardService>();

        var archive = await archives.CreateAsync("owner-3", new CreateArchiveRequest("Sam's Life", "Sam"));
        await memories.CreateAsync(archive.Id, new CreateMemoryRequest("Lake day", "We spent the afternoon at Clear Lake."));
        var status = await wizard.GetStatusAsync(archive.Id);
        status.Needed.Should().BeFalse();
        status.Populated.Should().BeTrue();
        status.Completed.Should().BeFalse();
    }

    [Fact]
    public async Task Conversation_stores_seed_topics_for_opening_question()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();

        var archive = await archives.CreateAsync("owner-4", new CreateArchiveRequest("Life", "Pat"));
        var created = await conversations.CreateAsync(archive.Id, new CreateConversationRequest(
            "Aria · first sit-down",
            SeedTopics: ["childhood", "family"]));
        created.SeedTopics.Should().Equal("childhood", "family");
        AriaInterviewPrompt.FallbackQuestion("Seed", 0, false, null, created.SeedTopics)
            .Should().Contain("child");
    }

    [Fact]
    public void DescribeArchiveFor_maps_who_chips()
    {
        FirstRunWizardService.DescribeArchiveFor("me").Should().Contain("account holder");
        FirstRunWizardService.DescribeArchiveFor("parent").Should().Contain("parent");
        FirstRunWizardService.DescribeArchiveFor("someone").Should().Contain("someone else");
        FirstRunWizardService.DescribeArchiveFor("mystery").Should().BeNull();
        FirstRunWizardService.DescribeArchiveFor(null).Should().BeNull();
    }

    [Fact]
    public async Task Complete_persists_archive_for_on_subject_notes()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var wizard = sp.GetRequiredService<FirstRunWizardService>();
        var people = sp.GetRequiredService<IPersonRepository>();

        var archive = await archives.CreateAsync("owner-4", new CreateArchiveRequest("Lee Life", "Lee"));
        await wizard.CompleteAsync(archive.Id, new FirstRunCompleteRequest(
            "Elena Lee",
            1948,
            "parent",
            Topics: ["family"]));

        var subject = (await people.ListAsync(archive.Id)).Single(p => p.IsSubject);
        subject.DisplayName.Should().Be("Elena Lee");
        subject.Notes.Should().Be("Archive is for a parent.");
    }
}
