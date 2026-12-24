using FluentAssertions;
using StoryTime.Application.DTOs;
using StoryTime.Application.Validation;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Application.Tests;

public class ProviderAndValidatorCoverageTests
{
    [Fact]
    public async Task DeterministicAi_And_LocalMedia_Work()
    {
        var ai = new DeterministicAiProvider();
        var json = await ai.CompleteAsync("Return ONLY a JSON array", "In 1972 my father was named Robert");
        json.Should().Contain("factType");
        var embedding = await ai.EmbedAsync("grandpa fishing trip");
        embedding.Should().HaveCount(256);
        var embeddingAgain = await new DeterministicAiProvider().EmbedAsync("grandpa fishing trip");
        embeddingAgain.Should().Equal(embedding, "deterministic embeddings must be stable across instances/processes");

        var media = new LocalDemoMediaProvider();
        (await media.TestConnectionAsync()).Should().BeTrue();
        var items = await media.SearchAsync(new Domain.Services.MediaSearchQuery(Year: 1999));
        items.Should().NotBeEmpty();
    }

    [Fact]
    public void AiProviderCatalog_Applies_Presets()
    {
        var openAi = new AiOptions { Provider = "ChatGPT" };
        AiProviderCatalog.ApplyDefaults(openAi);
        openAi.BaseUrl.Should().Be("https://api.openai.com");
        openAi.ChatModel.Should().Be("gpt-4o-mini");

        var gemini = new AiOptions { Provider = "Gemini", ApiKey = "key" };
        AiProviderCatalog.ApplyDefaults(gemini);
        gemini.BaseUrl.Should().Contain("generativelanguage.googleapis.com");

        AiProviderCatalog.UsesOpenAiApi("Grok").Should().BeTrue();
        AiProviderCatalog.IsDeterministic("Deterministic").Should().BeTrue();
    }

    [Fact]
    public async Task Validators_Reject_Invalid_Input()
    {
        var register = new AuthRegisterRequestValidator();
        (await register.ValidateAsync(new AuthRegisterRequest("ab", "Test", "User", "bad", "123", "x"))).IsValid.Should().BeFalse();

        var search = new SearchRequestValidator();
        (await search.ValidateAsync(new SearchRequest("", 0))).IsValid.Should().BeFalse();

        var turn = new AddTurnRequestValidator();
        (await turn.ValidateAsync(new AddTurnRequest("npc", "hi"))).IsValid.Should().BeFalse();
        (await turn.ValidateAsync(new AddTurnRequest("user", "hello"))).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task PlaceholderTts_Returns_Empty_For_Browser_Fallback()
    {
        var tts = new PlaceholderTtsProvider();
        var bytes = await tts.SynthesizeAsync("Hello", "warm");
        bytes.Should().BeEmpty();
    }
}
