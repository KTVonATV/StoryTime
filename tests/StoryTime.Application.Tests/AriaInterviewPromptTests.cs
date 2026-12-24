using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Infrastructure.Ai;

namespace StoryTime.Application.Tests;

public class AriaInterviewPromptTests
{
    [Fact]
    public void Instructions_Ban_Abstract_Advice_And_Ask_For_Events()
    {
        var text = AriaInterviewPrompt.SystemInstructions("Seed");
        text.Should().Contain("life-story interviewer");
        text.Should().Contain("specific event");
        text.Should().Contain("whose-voice");
        text.Should().Contain("what-advice");
        text.Should().Contain("Can you tell me about a time that happened?");
        text.Should().Contain("one question at a time");
        text.Should().Contain("Never invent facts");
        text.Should().Contain("Ask for the scene");
        text.Should().Contain("Follow the story");
        text.Should().Contain("dive deeper");
        text.Should().Contain("just mentioned");
        text.Should().Contain("stock follow-up");
        text.Should().NotContain("Be curious about people, places, years, and feelings");
        text.Should().NotContain("warm interview coach");
        text.Should().NotContain("Good shapes: Tell me about a time you moved house");
    }

    [Fact]
    public void Pass_Questions_Ask_For_Lived_Events_Not_Voice_Or_Advice()
    {
        foreach (var pass in new[] { "Seed", "Spine", "Scenes" })
        {
            var questions = AriaInterviewPrompt.PassQuestions(pass);
            questions.Should().NotBeEmpty();
            questions.Should().OnlyContain(q =>
                q.Contains("day", StringComparison.OrdinalIgnoreCase)
                || q.Contains("time you", StringComparison.OrdinalIgnoreCase)
                || q.Contains("happened", StringComparison.OrdinalIgnoreCase)
                || q.Contains("room", StringComparison.OrdinalIgnoreCase)
                || q.Contains("afternoon", StringComparison.OrdinalIgnoreCase));
            questions.Should().NotContain(q => q.Contains("whose voice", StringComparison.OrdinalIgnoreCase));
            questions.Should().NotContain(q => q.Contains("advice", StringComparison.OrdinalIgnoreCase));
            questions.Should().NotContain(q => q.Contains("introduce yourself", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Sanitize_Keeps_One_Question_And_Drops_Drafts()
    {
        AriaInterviewPrompt.SanitizeModelReply("Who else was there?\nWhat happened next?").Should()
            .Be("Who else was there?");
        AriaInterviewPrompt.SanitizeModelReply("Evidence-grounded draft (deterministic provider).").Should().BeNull();
        AriaInterviewPrompt.SanitizeModelReply("**What happened the day you started that job?**").Should()
            .Be("What happened the day you started that job?");
    }

    [Fact]
    public void LiveKit_Agent_Shares_The_Same_Interview_Rules()
    {
        var repo = RepoRoot();
        var py = File.ReadAllText(Path.Combine(repo, "agents", "interview", "agent.py"));
        var cs = AriaInterviewPrompt.SystemInstructions("Seed");
        foreach (var marker in new[]
                 {
                     "life-story interviewer",
                     "specific event",
                     "whose-voice",
                     "what-advice",
                     "Can you tell me about a time that happened?",
                     "one question at a time",
                     "Never invent facts",
                     "Ask for the scene",
                     "Follow the story",
                     "dive deeper",
                     "just mentioned",
                     "stock follow-up"
                 })
        {
            py.Should().Contain(marker);
            cs.Should().Contain(marker);
        }
        py.Should().NotContain("Be curious about people, places, years, and feelings");
        py.Should().NotContain("warm interview coach");
        py.Should().NotContain("Good shapes: Tell me about a time you moved house");
    }

    [Fact]
    public void UserPrompt_Highlights_Last_Answer_And_Asks_To_Stay()
    {
        var prompt = AriaInterviewPrompt.UserPrompt(
            [
                ("assistant", "When did you last move?"),
                ("user", "We left the yellow house on Oak Street in June of 1987.")
            ],
            "Seed",
            false);
        prompt.Should().Contain("LAST_ARIA_QUESTION");
        prompt.Should().Contain("When did you last move?");
        prompt.Should().Contain("LAST_NARRATOR_ANSWER");
        prompt.Should().Contain("yellow house on Oak Street");
        prompt.Should().Contain("stays inside that same event");
        prompt.Should().Contain("must mention a specific name");
        prompt.Should().Contain("Do not start a new chapter");
        prompt.Should().Contain("Narrator: We left the yellow house on Oak Street in June of 1987.");
    }

    [Fact]
    public void Chat_Messages_Are_The_Conversation_Plus_Follow_Up_Instruction()
    {
        var instruction = AriaInterviewPrompt.FollowUpInstruction("Seed", false);
        var messages = AriaInterviewPrompt.ToChatMessages(
            [
                ("assistant", "When did you last move?"),
                ("user", "We left Oak Street in 1987.")
            ],
            instruction);
        messages.Should().HaveCount(3);
        messages[0].Should().Be(("assistant", "When did you last move?"));
        messages[1].Should().Be(("user", "We left Oak Street in 1987."));
        messages[2].Role.Should().Be("user");
        messages[2].Content.Should().Be(instruction);
        instruction.Should().Contain("stays inside that same event");
    }

    [Fact]
    public void Fallback_Stays_On_The_Current_Scene_After_The_First_Answer()
    {
        var first = AriaInterviewPrompt.FallbackQuestion("Seed", 0, false);
        first.Should().Be(AriaInterviewPrompt.PassQuestions("Seed")[0]);

        var afterMove = AriaInterviewPrompt.FallbackQuestion("Seed", 1, false);
        afterMove.Should().Be("What happened next in that scene?");
        afterMove.Should().NotBe(AriaInterviewPrompt.PassQuestions("Seed")[1]);

        AriaInterviewPrompt.FallbackQuestion("Seed", 2, false).Should().Be("Who else was there that day?");
        AriaInterviewPrompt.FallbackQuestion("Seed", AriaInterviewPrompt.MaxQuestions(false), false)
            .Should().BeNull();

        AriaInterviewPrompt.ConcreteHook(
                "We left the yellow house on Oak Street in June of 1987. My brother Tom packed the truck.")
            .Should().Be("Oak Street");
        AriaInterviewPrompt.FallbackQuestion(
                "Seed",
                1,
                false,
                "We left the yellow house on Oak Street in June of 1987. My brother Tom packed the truck.")
            .Should().Be("What else do you remember about Oak Street that day?");

        // QA #61: typed lowercase answers must still yield a concrete hook.
        AriaInterviewPrompt.ConcreteHook("I remember painting the porch with my dad.")
            .Should().Be("painting");
        AriaInterviewPrompt.FallbackQuestion(
                "Seed",
                1,
                false,
                "I remember painting the porch with my dad.")
            .Should().Be("What else do you remember about painting that day?");
        AriaInterviewPrompt.IsStockStayOnScene("What happened next in that scene?").Should().BeTrue();
        AriaInterviewPrompt.IsStockStayOnScene("What else do you remember about painting that day?")
            .Should().BeFalse();
    }

    [Fact]
    public async Task NextQuestion_Recovers_From_A_Short_Abstract_Answer()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Seed talk", Pass: "Seed"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("assistant", "Tell me about a time you moved house. What was the last day in the old place like?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user", "My dad."));

        var next = await conversations.NextQuestionAsync(archive.Id, conversation.Id);
        next.Should().NotBeNull();
        next!.Question.Should().Be(AriaInterviewPrompt.RecoveryQuestion);
    }

    [Fact]
    public async Task NextQuestion_Follows_A_Told_Scene()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Scenes", Pass: "Scenes"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("assistant", "Tell me one ordinary day you can still see clearly. Where were you?"));
        await conversations.AddTurnAsync(archive.Id, conversation.Id, new AddTurnRequest("user",
            "It was the last Saturday in the yellow house on Oak Street. My brother and I packed the truck until dusk, and then we sat on the porch with lemonade while the movers taped the last boxes."));

        var next = await conversations.NextQuestionAsync(archive.Id, conversation.Id);
        next.Should().NotBeNull();
        // Deterministic provider returns a stock stay-on-scene line; with a concrete hook
        // available we ground the follow-up in the narrator's own words instead.
        next!.Question.Should().Be("What else do you remember about Oak Street that day?");
    }

    [Fact]
    public async Task NextQuestion_Grounds_Lowercase_Typed_Answers()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<ArchiveService>();
        var conversations = sp.GetRequiredService<ConversationService>();

        var archive = await archives.CreateAsync("owner-1", new CreateArchiveRequest("Archive", "Pat"));
        var conversation = await conversations.CreateAsync(archive.Id, new CreateConversationRequest("Seed talk", Pass: "Seed"));
        await conversations.StartAsync(archive.Id, conversation.Id);
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("assistant", "Tell me about a time you moved house. What was the last day in the old place like?"));
        // QA #61 repro wording, lengthened so the deterministic interviewer does not
        // treat it as an abstract one-liner and recover with the generic event prompt.
        await conversations.AddTurnAsync(archive.Id, conversation.Id,
            new AddTurnRequest("user",
                "I remember painting the porch with my dad until dusk, and we laughed about the drips on the steps."));

        var next = await conversations.NextQuestionAsync(archive.Id, conversation.Id);
        next.Should().NotBeNull();
        next!.Question.Should().Be("What else do you remember about painting that day?");
        next.Question.Should().NotContain("picture");
        next.Question.Should().NotBe("What happened next in that scene?");
    }

    [Fact]
    public async Task Deterministic_Provider_Answers_Interview_Prompts()
    {
        var ai = new DeterministicAiProvider();
        var system = AriaInterviewPrompt.SystemInstructions("Seed");
        var shortPrompt = AriaInterviewPrompt.UserPrompt(
            [("assistant", "What happened the day you started that job?"), ("user", "Fine.")],
            "Seed",
            false);
        (await ai.CompleteAsync(system, shortPrompt)).Should().Be(AriaInterviewPrompt.RecoveryQuestion);

        var longPrompt = AriaInterviewPrompt.UserPrompt(
            [("assistant", "Where were you?"), ("user", "We were in the kitchen of the yellow house and my mother was frying eggs while the radio played.")],
            "Seed",
            false);
        (await ai.CompleteAsync(system, longPrompt)).Should().Be("What happened next in that scene?");
    }

    [Fact]
    public void Question_limit_stays_8_or_5_with_cognitive_support_and_no_next_question_is_asked_at_it()
    {
        AriaInterviewPrompt.MaxQuestions(false).Should().Be(8);
        AriaInterviewPrompt.MaxQuestions(true).Should().Be(5);
        AriaInterviewPrompt.FallbackQuestion("Seed", 8, false).Should().BeNull();
        AriaInterviewPrompt.FallbackQuestion("Seed", 5, true).Should().BeNull();
    }

    [Fact]
    public void Closing_reply_and_notice_are_short_neutral_and_not_a_question()
    {
        AriaInterviewPrompt.ClosingReply.Should().NotBeNullOrWhiteSpace();
        AriaInterviewPrompt.ClosingReply.Length.Should().BeLessThan(120);
        AriaInterviewPrompt.ClosingReply.Should().NotContain("?");
        AriaInterviewPrompt.ClosingReply.Should().ContainEquivalentOf("complete");
        AriaInterviewPrompt.CompleteNotice.Should().Be("Interview complete");
        // Aria's reply must pass the same sanitizer as model replies (no markdown, one short block).
        AriaInterviewPrompt.SanitizeModelReply(AriaInterviewPrompt.ClosingReply).Should().Be(AriaInterviewPrompt.ClosingReply);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "agents", "interview", "agent.py")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate the StoryTime repo root.");
    }
}
