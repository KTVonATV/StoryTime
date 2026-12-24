using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using StoryTime.Application;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class StoryTimeApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), $"storytime-api-test-media-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("UseInMemoryDatabase", "true");
        builder.UseSetting("InMemoryDatabaseName", _dbName);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("Ai:Provider", "Deterministic");
        builder.UseSetting("Immich:Enabled", "false");
        builder.UseSetting("MediaStorage:RootPath", _mediaRoot);
        builder.UseSetting("Jwt:SigningKey", "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!");
        builder.UseSetting("Site:Name", "");
        builder.UseSetting("Site:Domain", "");
        builder.UseSetting("Site:Tagline", "");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseInMemoryDatabase"] = "true",
                ["InMemoryDatabaseName"] = _dbName,
                ["ConnectionStrings:Redis"] = "",
                ["Ai:Provider"] = "Deterministic",
                ["Immich:Enabled"] = "false",
                ["MediaStorage:RootPath"] = _mediaRoot,
                ["Jwt:SigningKey"] = "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!",
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["Site:Name"] = "",
                ["Site:Domain"] = "",
                ["Site:Tagline"] = ""
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_mediaRoot))
        {
            try { Directory.Delete(_mediaRoot, recursive: true); } catch { }
        }
    }
}

public class AuthApiTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly HttpClient _client;

    public AuthApiTests(StoryTimeApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Register_And_Login_Return_Jwt()
    {
        var email = $"user_{Guid.NewGuid():N}@example.com";
        var auth = await RegisterConfirmedAsync(_client, email, "Test User");
        auth.Token.Should().NotBeNullOrWhiteSpace();

        var login = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "Str0ng!Pass99"));
        login.EnsureSuccessStatusCode();
        var loginAuth = await login.Content.ReadFromJsonAsync<AuthResponse>();
        loginAuth!.Email.Should().Be(email);
    }

    [Fact]
    public async Task Features_Returns_Default_StoryTime_Brand()
    {
        var features = await _client.GetFromJsonAsync<AuthFeaturesDto>("/api/auth/features");
        features.Should().NotBeNull();
        features!.SiteName.Should().Be(SiteBrand.DefaultName);
        features.Tagline.Should().Be(SiteBrand.DefaultTagline);
        features.SiteDomain.Should().BeNull();
    }

    [Fact]
    public async Task Weak_Password_Is_Rejected()
    {
        var email = $"weak_{Guid.NewGuid():N}@example.com";
        var response = await _client.PostAsJsonAsync("/api/auth/register",
            new AuthRegisterRequest($"user_{Guid.NewGuid():N}"[..12], "Test", "User", email, "5551234567", "short"));
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Forgot_And_Reset_Password()
    {
        var email = $"reset_{Guid.NewGuid():N}@example.com";
        await RegisterConfirmedAsync(_client, email);

        var forgot = await _client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));
        forgot.EnsureSuccessStatusCode();
        var forgotBody = (await forgot.Content.ReadFromJsonAsync<ForgotPasswordResponse>())!;
        forgotBody.ResetToken.Should().NotBeNullOrWhiteSpace();

        var reset = await _client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest(email, forgotBody.ResetToken!, "AnotherStr0ng!Pass"));
        reset.EnsureSuccessStatusCode();

        var oldLogin = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "Str0ng!Pass99"));
        oldLogin.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);

        var newLogin = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "AnotherStr0ng!Pass"));
        newLogin.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Resend_Confirmation_Then_Login()
    {
        var email = $"pending_{Guid.NewGuid():N}@example.com";
        var register = await _client.PostAsJsonAsync("/api/auth/register", CreateRegisterRequest(email));
        register.EnsureSuccessStatusCode();

        var blocked = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "Str0ng!Pass99"));
        blocked.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        var blockedBody = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        blockedBody.GetProperty("error").GetString().Should().Be("Confirm your email.");

        var unknown = await _client.PostAsJsonAsync("/api/auth/resend-confirmation",
            new ResendConfirmationRequest("missing@example.com"));
        unknown.EnsureSuccessStatusCode();
        var unknownBody = (await unknown.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;
        unknownBody.ConfirmationToken.Should().BeNull();

        var resend = await _client.PostAsJsonAsync("/api/auth/resend-confirmation", new ResendConfirmationRequest(email));
        resend.EnsureSuccessStatusCode();
        var resendBody = (await resend.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;
        resendBody.ConfirmationToken.Should().NotBeNullOrWhiteSpace();

        var confirm = await _client.PostAsJsonAsync("/api/auth/confirm-email",
            new ConfirmEmailRequest(email, resendBody.ConfirmationToken!));
        confirm.EnsureSuccessStatusCode();

        var allowed = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "Str0ng!Pass99"));
        allowed.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Login_Wrong_Password_Does_Not_Prompt_Confirm()
    {
        var email = $"pending_pw_{Guid.NewGuid():N}@example.com";
        var register = await _client.PostAsJsonAsync("/api/auth/register", CreateRegisterRequest(email));
        register.EnsureSuccessStatusCode();

        var wrong = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "not-the-password"));
        wrong.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);

        var blocked = await _client.PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, "Str0ng!Pass99"));
        blocked.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
        var blockedBody = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        blockedBody.GetProperty("error").GetString().Should().Be("Confirm your email.");
    }

    [Fact]
    public async Task Resend_Confirmation_Is_Non_Enumerating_And_Throttled()
    {
        var pendingEmail = $"pending_enum_{Guid.NewGuid():N}@example.com";
        var register = await _client.PostAsJsonAsync("/api/auth/register", CreateRegisterRequest(pendingEmail));
        register.EnsureSuccessStatusCode();

        var unknown = await _client.PostAsJsonAsync("/api/auth/resend-confirmation",
            new ResendConfirmationRequest("missing@example.com"));
        unknown.EnsureSuccessStatusCode();
        var unknownBody = (await unknown.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;

        var first = await _client.PostAsJsonAsync("/api/auth/resend-confirmation",
            new ResendConfirmationRequest(pendingEmail));
        first.EnsureSuccessStatusCode();
        var firstBody = (await first.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;
        firstBody.Message.Should().Be(unknownBody.Message);
        firstBody.ConfirmationToken.Should().NotBeNullOrWhiteSpace();

        var second = await _client.PostAsJsonAsync("/api/auth/resend-confirmation",
            new ResendConfirmationRequest(pendingEmail));
        second.EnsureSuccessStatusCode();
        var secondBody = (await second.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;
        secondBody.Message.Should().Be(unknownBody.Message);
        secondBody.ConfirmationToken.Should().BeNull();

        var confirmedEmail = $"confirmed_enum_{Guid.NewGuid():N}@example.com";
        await RegisterConfirmedAsync(_client, confirmedEmail);
        var confirmed = await _client.PostAsJsonAsync("/api/auth/resend-confirmation",
            new ResendConfirmationRequest(confirmedEmail));
        confirmed.EnsureSuccessStatusCode();
        var confirmedBody = (await confirmed.Content.ReadFromJsonAsync<ResendConfirmationResponse>())!;
        confirmedBody.Message.Should().Be(unknownBody.Message);
        confirmedBody.ConfirmationToken.Should().BeNull();
    }

    internal static AuthRegisterRequest CreateRegisterRequest(string email, string displayName = "User", string? username = null)
    {
        var parts = displayName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var firstName = parts.Length > 0 ? parts[0] : "User";
        var lastName = parts.Length > 1 ? parts[1] : "User";
        username ??= $"user_{Guid.NewGuid():N}"[..12];
        return new AuthRegisterRequest(username, firstName, lastName, email, "5551234567", "Str0ng!Pass99");
    }

    internal static async Task<AuthResponse> RegisterConfirmedAsync(HttpClient client, string email, string displayName = "User")
    {
        var register = await client.PostAsJsonAsync("/api/auth/register", CreateRegisterRequest(email, displayName));
        register.EnsureSuccessStatusCode();
        var pending = (await register.Content.ReadFromJsonAsync<AuthResponse>())!;
        if (!pending.RequiresEmailConfirmation)
            return pending;

        pending.EmailConfirmationToken.Should().NotBeNullOrWhiteSpace();
        var confirm = await client.PostAsJsonAsync("/api/auth/confirm-email",
            new ConfirmEmailRequest(pending.Email, pending.EmailConfirmationToken!));
        confirm.EnsureSuccessStatusCode();
        return (await confirm.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}

public class LifeGraphApiTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;

    public LifeGraphApiTests(StoryTimeApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, Guid ArchiveId)> AuthenticatedClientAsync()
    {
        var client = _factory.CreateClient();
        var email = $"api_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Api User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    [Fact]
    public async Task People_Events_Memories_RoundTrip()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var person = await client.PostAsJsonAsync($"/api/archives/{archiveId}/people",
            new CreatePersonRequest("Grandpa Joe", "Joe", "Smith", "Grandpa"));
        person.EnsureSuccessStatusCode();

        var ev = await client.PostAsJsonAsync($"/api/archives/{archiveId}/events",
            new CreateLifeEventRequest("Fishing trip", "Caught the big one", 1988, 7, 4, "Travel"));
        ev.EnsureSuccessStatusCode();

        var memory = await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Lake day", "Fishing with Grandpa Joe", "joyful", 1988));
        memory.EnsureSuccessStatusCode();

        var people = await client.GetFromJsonAsync<List<PersonDto>>($"/api/archives/{archiveId}/people");
        people!.Should().Contain(p => p.DisplayName == "Grandpa Joe");

        var timeline = await client.GetFromJsonAsync<List<TimelineItemDto>>($"/api/archives/{archiveId}/timeline");
        timeline!.Should().Contain(t => t.Title == "Fishing trip");

        var memoryDto = (await memory.Content.ReadFromJsonAsync<MemoryDto>())!;
        var detail = await client.GetFromJsonAsync<MemoryDetailDto>($"/api/archives/{archiveId}/memories/{memoryDto.Id}");
        detail!.Title.Should().Be("Lake day");
        detail.Content.Should().Contain("Grandpa Joe");
        detail.PeriodLabel.Should().NotBeNullOrWhiteSpace();

        var filtered = await client.GetFromJsonAsync<List<MemoryDto>>(
            $"/api/archives/{archiveId}/memories?decade=1980&sort=title");
        filtered!.Should().Contain(m => m.Id == memoryDto.Id);
    }

    [Fact]
    public async Task Create_Conversation_Accepts_CognitiveSupportEnabled_Json_Key()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var byEnabled = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new { title = "CS enabled key", cognitiveSupportEnabled = true });
        byEnabled.EnsureSuccessStatusCode();
        (await byEnabled.Content.ReadFromJsonAsync<ConversationDto>())!
            .CognitiveSupportEnabled.Should().BeTrue();

        var byLegacy = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new { title = "CS legacy key", cognitiveSupport = true });
        byLegacy.EnsureSuccessStatusCode();
        (await byLegacy.Content.ReadFromJsonAsync<ConversationDto>())!
            .CognitiveSupportEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Interview_Process_And_Search_Flow()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("About Grandpa"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;

        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user", "In 1975 Grandpa took me fishing every weekend near Clear Lake."));
        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/complete",
            new CompleteConversationRequest("Fishing memories"));

        var processed = await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/process", null);
        processed.EnsureSuccessStatusCode();
        var curiosity = await processed.Content.ReadFromJsonAsync<CuriosityResultDto>();
        curiosity!.Facts.Should().NotBeEmpty();

        var search = await client.PostAsJsonAsync($"/api/archives/{archiveId}/search", new SearchRequest("fishing trip Grandpa"));
        search.EnsureSuccessStatusCode();
        var hits = await search.Content.ReadFromJsonAsync<List<SearchHitDto>>();
        hits.Should().NotBeNull();
    }

    [Fact]
    public async Task Interview_Abandon_Marks_Abandoned()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Leave this"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/start", null))
            .EnsureSuccessStatusCode();

        var abandoned = await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/abandon", null);
        abandoned.EnsureSuccessStatusCode();
        var dto = await abandoned.Content.ReadFromJsonAsync<ConversationDto>();
        dto!.Status.Should().Be("Abandoned");
    }

    [Fact]
    public async Task Interview_Next_Question_Asks_For_A_Scene()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Seed talk", Pass: "Seed"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/start", null))
            .EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("assistant", "Tell me about a time you moved house. What was the last day in the old place like?")))
            .EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user", "My dad.")))
            .EnsureSuccessStatusCode();

        var next = await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/next-question", null);
        next.EnsureSuccessStatusCode();
        var dto = await next.Content.ReadFromJsonAsync<NextInterviewQuestionDto>();
        dto!.Question.Should().NotBeNullOrWhiteSpace();
        dto.Question.Should().Be(AriaInterviewPrompt.RecoveryQuestion);
        dto.Question!.ToLowerInvariant().Should().NotContain("whose voice");
        dto.Question.ToLowerInvariant().Should().NotContain("advice");
    }

    [Fact]
    public async Task Beliefs_Evolve_And_Narratives_Generate()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var beliefResponse = await client.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs",
            new CreateBeliefRequest("Retirement", "Retire at 55", 0.8, 2000));
        beliefResponse.EnsureSuccessStatusCode();
        var belief = (await beliefResponse.Content.ReadFromJsonAsync<BeliefDto>())!;

        var evolved = await client.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs/{belief.Id}/evolve",
            new EvolveBeliefRequest("Keep working joyfully", 0.9, 2020));
        evolved.EnsureSuccessStatusCode();

        var narrative = await client.PostAsJsonAsync($"/api/archives/{archiveId}/narratives/generate",
            new GenerateNarrativeRequest("Autobiography", "A life in progress"));
        narrative.EnsureSuccessStatusCode();

        var export = await client.GetAsync($"/api/archives/{archiveId}/export");
        export.EnsureSuccessStatusCode();
        var json = await export.Content.ReadAsStringAsync();
        json.Should().Contain("Retirement");
    }

    [Fact]
    public async Task Media_Sync_And_Photo_Interview_Plan()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var sync = await client.PostAsync($"/api/archives/{archiveId}/media/sync?year=1998", null);
        sync.EnsureSuccessStatusCode();

        var plan = await client.GetFromJsonAsync<PhotoInterviewPlanDto>($"/api/archives/{archiveId}/curiosity/photo-interview");
        plan!.Questions.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Photo_Libraries_Upload_Skip_And_Exclude()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var libraries = await client.GetFromJsonAsync<List<PhotoLibraryDto>>($"/api/archives/{archiveId}/media/libraries");
        libraries.Should().NotBeNull();
        libraries!.Select(l => l.Provider).Should().Contain(["Immich", "Local", "GooglePhotos", "ApplePhotos"]);
        libraries.First(l => l.Provider == "ApplePhotos").LimitNote.Should().Contain("iCloud");

        var apple = await client.PostAsync($"/api/archives/{archiveId}/media/libraries/apple", null);
        apple.EnsureSuccessStatusCode();

        var one = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("skip-a", "First", "http://example/a.jpg", DateTimeOffset.UtcNow.AddYears(-10), "Local"));
        one.EnsureSuccessStatusCode();
        var two = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("skip-b", "Second", "http://example/b.jpg", DateTimeOffset.UtcNow.AddYears(-8), "GooglePhotos"));
        two.EnsureSuccessStatusCode();
        var first = (await one.Content.ReadFromJsonAsync<MediaAssetDto>())!;
        var second = (await two.Content.ReadFromJsonAsync<MediaAssetDto>())!;
        second.Provider.Should().Be("GooglePhotos");

        var plan = await client.GetFromJsonAsync<PhotoInterviewPlanDto>($"/api/archives/{archiveId}/curiosity/photo-interview");
        plan!.MediaAssetId.Should().NotBeNull();
        plan.Questions[0].Should().Contain("picture");

        var excluded = await client.GetFromJsonAsync<PhotoInterviewPlanDto>(
            $"/api/archives/{archiveId}/curiosity/photo-interview?exclude={first.Id},{second.Id}");
        excluded!.MediaAssetId.Should().BeNull();
        excluded.Questions.Should().Contain(q => q.Contains("unused pictures") || q.Contains("wrap up"));
    }

    [Fact]
    public async Task Goals_Orgs_Relationships_Documents_RoundTrip()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var p1 = await client.PostAsJsonAsync($"/api/archives/{archiveId}/people",
            new CreatePersonRequest("Alex", "Alex", "Rivera"));
        p1.EnsureSuccessStatusCode();
        var person1 = (await p1.Content.ReadFromJsonAsync<PersonDto>())!;
        var p2 = await client.PostAsJsonAsync($"/api/archives/{archiveId}/people",
            new CreatePersonRequest("Sam", "Sam", "Rivera"));
        p2.EnsureSuccessStatusCode();
        var person2 = (await p2.Content.ReadFromJsonAsync<PersonDto>())!;

        var rel = await client.PostAsJsonAsync($"/api/archives/{archiveId}/relationships",
            new CreateRelationshipRequest(person1.Id, person2.Id, "Sibling", "twins"));
        rel.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<List<RelationshipDto>>($"/api/archives/{archiveId}/relationships"))!
            .Should().Contain(r => r.Type == "Sibling");

        var org = await client.PostAsJsonAsync($"/api/archives/{archiveId}/organizations",
            new CreateOrganizationRequest("Clear Lake School", "School", "Elementary"));
        org.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<List<OrganizationDto>>($"/api/archives/{archiveId}/organizations"))!
            .Should().Contain(o => o.Name == "Clear Lake School");

        var goal = await client.PostAsJsonAsync($"/api/archives/{archiveId}/goals",
            new CreateGoalRequest("Write the memoir", "Finish chapter drafts"));
        goal.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<List<GoalDto>>($"/api/archives/{archiveId}/goals"))!
            .Should().Contain(g => g.Title == "Write the memoir");

        var doc = await client.PostAsJsonAsync($"/api/archives/{archiveId}/documents",
            new CreateDocumentRequest("Birth certificate", "Certificate", "Official copy", "docs/birth.pdf", null, person1.Id));
        doc.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<List<DocumentAssetDto>>($"/api/archives/{archiveId}/documents"))!
            .Should().Contain(d => d.Title == "Birth certificate");

        var place = await client.PostAsJsonAsync($"/api/archives/{archiveId}/places",
            new CreatePlaceRequest("Clear Lake", "Clear Lake", "Iowa", "USA"));
        place.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<List<PlaceDto>>($"/api/archives/{archiveId}/places"))!
            .Should().Contain(p => p.Name == "Clear Lake");
    }

    [Fact]
    public async Task Unauthorized_Requests_Are_Blocked()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/archives");
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Speech_Synthesize_And_Media_Import()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var tts = await client.PostAsJsonAsync($"/api/archives/{archiveId}/speech/synthesize",
            new SynthesizeSpeechRequest("Hello StoryTime", "warm"));
        // Placeholder TTS returns 204 so clients use browser speechSynthesis.
        ((int)tts.StatusCode).Should().BeOneOf(200, 204);
        if (tts.StatusCode == System.Net.HttpStatusCode.OK)
            (await tts.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();

        var import = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("local-api-1", "Imported", "http://example/a.jpg", DateTimeOffset.UtcNow.AddYears(-5)));
        import.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Person_Update_Event_With_Media_Export_Zip_And_Transcribe()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var createdPerson = await client.PostAsJsonAsync($"/api/archives/{archiveId}/people",
            new CreatePersonRequest("Jordan", "Jordan", "Lee"));
        createdPerson.EnsureSuccessStatusCode();
        var person = (await createdPerson.Content.ReadFromJsonAsync<PersonDto>())!;

        var updated = await client.PutAsJsonAsync($"/api/archives/{archiveId}/people/{person.Id}",
            new UpdatePersonRequest("Jordan Lee", "Jordan", "Lee", "Jo", "Grew up near the lake", "Family notes"));
        updated.EnsureSuccessStatusCode();
        var personDto = (await updated.Content.ReadFromJsonAsync<PersonDto>())!;
        personDto.DisplayName.Should().Be("Jordan Lee");
        personDto.Biography.Should().Contain("lake");

        var mediaImport = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("timeline-media-1", "Lake photo", "http://example/lake.jpg", DateTimeOffset.UtcNow.AddYears(-20)));
        mediaImport.EnsureSuccessStatusCode();
        var media = (await mediaImport.Content.ReadFromJsonAsync<MediaAssetDto>())!;

        var ev = await client.PostAsJsonAsync($"/api/archives/{archiveId}/events",
            new CreateLifeEventRequest("Lake weekend", "Family at the lake", 2001, 6, 15, "Family", PlaceId: null, ParticipantIds: [person.Id], MediaAssetIds: [media.Id]));
        ev.EnsureSuccessStatusCode();

        var timeline = await client.GetFromJsonAsync<List<TimelineItemDto>>($"/api/archives/{archiveId}/timeline");
        var item = timeline!.Single(t => t.Title == "Lake weekend");
        item.ParticipantIds.Should().Contain(person.Id);
        item.MediaAssetIds.Should().Contain(media.Id);

        var zip = await client.GetAsync($"/api/archives/{archiveId}/export/zip");
        zip.EnsureSuccessStatusCode();
        zip.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        (await zip.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(20);

        var conversationResponse = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Voice note"));
        conversationResponse.EnsureSuccessStatusCode();
        var conversation = (await conversationResponse.Content.ReadFromJsonAsync<ConversationDto>())!;

        using var form = new MultipartFormDataContent();
        var wavBytes = await File.ReadAllBytesAsync(TestAudio.JfkWavPath);
        wavBytes.Length.Should().BeGreaterThan(10_000, "JFK fixture must be a real speech WAV");
        System.Text.Encoding.ASCII.GetString(wavBytes.AsSpan(0, 4)).Should().Be("RIFF");
        var audio = new ByteArrayContent(wavBytes);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "jfk.wav");
        var transcriptResponse = await client.PostAsync(
            $"/api/archives/{archiveId}/speech/transcribe?conversationId={conversation.Id}", form);
        transcriptResponse.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await transcriptResponse.Content.ReadAsStringAsync());
        var text = doc.RootElement.GetProperty("transcript").GetString();
        text.Should().Contain("transcription");
        text.Should().Contain("SttBaseUrl");

        // Immediate response must attach the fixture transcript to the conversation.
        var turns = doc.RootElement.GetProperty("conversation").GetProperty("turns").EnumerateArray().ToList();
        turns.Should().Contain(t =>
            t.GetProperty("role").GetString() == "user"
            && (t.GetProperty("content").GetString() ?? "").Contains("speech transcript", StringComparison.OrdinalIgnoreCase));

        var withSpeech = await client.GetFromJsonAsync<ConversationDto>(
            $"/api/archives/{archiveId}/conversations/{conversation.Id}");
        withSpeech!.Status.Should().Be("InProgress");
        withSpeech.Turns.Should().NotBeEmpty("speech turns must persist after upload of real WAV");
        withSpeech.Turns.Should().Contain(t =>
            t.Role == "user" && t.Content.Contains("SttBaseUrl", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Fact_Promote_Resolves_Into_Graph()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Beliefs talk"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;

        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user", "I believe kindness is the most important value in a family."));
        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/complete",
            new CompleteConversationRequest("Values"));

        var processed = await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/process", null);
        processed.EnsureSuccessStatusCode();

        var facts = await client.GetFromJsonAsync<List<ExtractedFactDto>>($"/api/archives/{archiveId}/facts?status=Proposed");
        facts.Should().NotBeEmpty();
        var fact = facts!.First();

        var review = await client.PostAsJsonAsync($"/api/archives/{archiveId}/facts/{fact.Id}/review",
            new ReviewFactRequest("promote", "Looks solid"));
        review.EnsureSuccessStatusCode();
        var promoted = (await review.Content.ReadFromJsonAsync<ExtractedFactDto>())!;
        promoted.ReviewStatus.Should().Be("Promoted");
        promoted.ReviewNotes.Should().Be("Looks solid");
        promoted.IsResolved.Should().BeTrue();

        var rejectedList = await client.GetFromJsonAsync<List<ExtractedFactDto>>($"/api/archives/{archiveId}/facts?status=Rejected");
        rejectedList.Should().NotBeNull();
    }

    [Fact]
    public async Task Belief_History_Returns_Versions()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs",
            new CreateBeliefRequest("Work", "Retire early", 0.8, 2005));
        created.EnsureSuccessStatusCode();
        var belief = (await created.Content.ReadFromJsonAsync<BeliefDto>())!;

        await client.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs/{belief.Id}/evolve",
            new EvolveBeliefRequest("Keep crafting joyfully", 0.9, 2020));

        var history = await client.GetFromJsonAsync<List<BeliefDto>>($"/api/archives/{archiveId}/beliefs/{belief.Id}/history");
        history.Should().NotBeNull();
        history!.Count.Should().BeGreaterThanOrEqualTo(2);
        history.Should().Contain(b => b.IsCurrent && b.Statement.Contains("joyfully"));
        history.Should().Contain(b => !b.IsCurrent && b.Statement.Contains("Retire"));
    }

    [Fact]
    public async Task Photo_Interview_Plan_Respects_Pass()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var seed = await client.GetFromJsonAsync<PhotoInterviewPlanDto>(
            $"/api/archives/{archiveId}/curiosity/photo-interview?pass=Seed");
        seed!.Questions.Should().Contain(q => q.Contains("day", StringComparison.OrdinalIgnoreCase) || q.Contains("photo", StringComparison.OrdinalIgnoreCase));
        seed.Questions.Should().NotContain(q => q.Contains("whose voice", StringComparison.OrdinalIgnoreCase));
        seed.Questions.Should().NotContain(q => q.Contains("advice", StringComparison.OrdinalIgnoreCase));

        var spine = await client.GetFromJsonAsync<PhotoInterviewPlanDto>(
            $"/api/archives/{archiveId}/curiosity/photo-interview?pass=Spine&cognitiveSupport=true");
        spine!.Questions.Should().Contain(q => q.Contains("day", StringComparison.OrdinalIgnoreCase) || q.Contains("year", StringComparison.OrdinalIgnoreCase));
        spine.Questions.Count.Should().BeLessThanOrEqualTo(5);
    }

    [Fact]
    public async Task Goal_Status_Update_And_Media_Import()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/goals",
            new CreateGoalRequest("Finish the memoir", "Draft chapters"));
        created.EnsureSuccessStatusCode();
        var goal = (await created.Content.ReadFromJsonAsync<GoalDto>())!;

        var updated = await client.PutAsJsonAsync($"/api/archives/{archiveId}/goals/{goal.Id}",
            new UpdateGoalRequest(goal.Title, goal.Description, "Achieved"));
        updated.EnsureSuccessStatusCode();
        var goalDto = (await updated.Content.ReadFromJsonAsync<GoalDto>())!;
        goalDto.Status.Should().Be("Achieved");

        var import = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("goal-test-media", "Desk photo", "http://example/desk.jpg"));
        import.EnsureSuccessStatusCode();
    }
}

public class HealthTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly HttpClient _client;
    public HealthTests(StoryTimeApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_Endpoint_Is_Reachable()
    {
        var response = await _client.GetAsync("/health");
        response.IsSuccessStatusCode.Should().BeTrue();
    }
}

public class CustomDomainApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = Guid.NewGuid().ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("UseInMemoryDatabase", "true");
        builder.UseSetting("InMemoryDatabaseName", _dbName);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("Ai:Provider", "Deterministic");
        builder.UseSetting("Immich:Enabled", "false");
        builder.UseSetting("Jwt:SigningKey", "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!");
        builder.UseSetting("Site:Domain", "storiesbycampfire.com");
        builder.UseSetting("Site:Name", "");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["UseInMemoryDatabase"] = "true",
                ["InMemoryDatabaseName"] = _dbName,
                ["ConnectionStrings:Redis"] = "",
                ["Ai:Provider"] = "Deterministic",
                ["Immich:Enabled"] = "false",
                ["Jwt:SigningKey"] = "TEST_ONLY_SIGNING_KEY_MUST_BE_32_CHARS_MIN!!",
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["Site:Domain"] = "storiesbycampfire.com",
                ["Site:Name"] = "",
                ["Site:Tagline"] = ""
            });
        });
    }
}

public class CustomDomainBrandApiTests : IClassFixture<CustomDomainApiFactory>
{
    private readonly HttpClient _client;

    public CustomDomainBrandApiTests(CustomDomainApiFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Features_Uses_Domain_As_Site_Name_When_Name_Is_Empty()
    {
        var features = await _client.GetFromJsonAsync<AuthFeaturesDto>("/api/auth/features");
        features.Should().NotBeNull();
        features!.SiteDomain.Should().Be("storiesbycampfire.com");
        features.SiteName.Should().Be("storiesbycampfire.com");
    }
}
