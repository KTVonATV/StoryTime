using StoryTime.Infrastructure.Stories;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using FluentValidation;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Ai;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Media;

namespace StoryTime.Api.Endpoints;

public static class ArchiveEndpoints
{
    private static readonly HashSet<string> AllowedAudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".m4a", ".webm", ".ogg"
    };

    private static readonly HashSet<string> AllowedAudioContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "audio/wav", "audio/x-wav", "audio/wave", "audio/mpeg", "audio/mp3",
        "audio/mp4", "audio/m4a", "audio/webm", "audio/ogg", "application/ogg",
        "application/octet-stream"
    };

    public static IEndpointRouteBuilder MapArchiveEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().RequireRateLimiting("api");

        api.MapGet("/archives", async (ClaimsPrincipal user, ArchiveService service) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await service.ListForOwnerAsync(userId));
        });

        api.MapPost("/archives", async (ClaimsPrincipal user, CreateArchiveRequest request, IValidator<CreateArchiveRequest> validator, ArchiveService service, AuthService authService) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var archive = await service.CreateAsync(userId, request);
            await authService.SetDefaultArchiveAsync(userId, archive.Id);
            return Results.Created($"/api/archives/{archive.Id}", archive);
        });

        api.MapGet("/media/provider/status", async (MediaService service) =>
            Results.Ok(new { connected = await service.TestProviderAsync() }));

        var archives = api.MapGroup("/archives/{archiveId:guid}")
            .AddEndpointFilter(ArchiveAccessFilters.ViewerAccessFilter);

        archives.MapGet(string.Empty, async (Guid archiveId, ArchiveService service) =>
        {
            var archive = await service.GetAsync(archiveId);
            return archive is null ? Results.NotFound() : Results.Ok(archive);
        });
        archives.MapPut("/settings", async (Guid archiveId, UpdateArchiveSettingsRequest request, ArchiveService service) =>
        {
            var archive = await service.UpdateSettingsAsync(archiveId, request);
            return archive is null ? Results.NotFound() : Results.Ok(archive);
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);

        archives.MapGet("/first-run", async (Guid archiveId, FirstRunWizardService firstRun) =>
            Results.Ok(await firstRun.GetStatusAsync(archiveId)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/first-run", async (
            Guid archiveId,
            FirstRunCompleteRequest request,
            IValidator<FirstRunCompleteRequest> validator,
            FirstRunWizardService firstRun) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await firstRun.CompleteAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/first-run/skip", async (Guid archiveId, FirstRunWizardService firstRun) =>
            Results.Ok(await firstRun.SkipAsync(archiveId)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);


        archives.MapPost("/shares", async (Guid archiveId, ClaimsPrincipal user, CreateStoryShareRequest request, StoryShareService shares) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await shares.ShareAsync(userId, archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/shares/bulk", async (Guid archiveId, ClaimsPrincipal user, CreateBulkStoryShareRequest request, StoryShareService shares) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await shares.ShareBulkAsync(userId, archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/shares", async (Guid archiveId, StoryShareService shares) =>
            Results.Ok(await shares.ListOutgoingAsync(archiveId)));
        archives.MapDelete("/shares/{shareId:guid}", async (Guid archiveId, Guid shareId, ClaimsPrincipal user, StoryShareService shares) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var removed = await shares.UnshareAsync(userId, shareId, expectedSourceArchiveId: archiveId);
            return removed ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/curiosity/share-suggestions", async (Guid archiveId, ClaimsPrincipal user, ShareSuggestionsRequest? request, StoryShareService shares) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await shares.SuggestSharesAsync(userId, archiveId, request?.MentionedPersonIds));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/shares/family-safe-summary", async (
            Guid archiveId,
            ClaimsPrincipal user,
            FamilySafeSummaryRequest request,
            IValidator<FamilySafeSummaryRequest> validator,
            FamilySafeSummaryService summaries,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await summaries.DraftAsync(userId, archiveId, request, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/people", async (Guid archiveId, int? skip, int? take, PersonService service) =>
            Results.Ok(Page(await service.ListAsync(archiveId), skip, take)));
        archives.MapPost("/people", async (Guid archiveId, CreatePersonRequest request, IValidator<CreatePersonRequest> validator, PersonService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Created($"/api/archives/{archiveId}/people", await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/people/{id:guid}", async (Guid archiveId, Guid id, PersonService service) =>
        {
            var person = await service.GetAsync(archiveId, id);
            return person is null ? Results.NotFound() : Results.Ok(person);
        });
        archives.MapPut("/people/{id:guid}", async (Guid archiveId, Guid id, UpdatePersonRequest request, PersonService service) =>
        {
            var person = await service.UpdateAsync(archiveId, id, request);
            return person is null ? Results.NotFound() : Results.Ok(person);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/relationships", async (Guid archiveId, PersonService service) =>
            Results.Ok(await service.ListRelationshipsAsync(archiveId)));
        archives.MapPost("/relationships", async (
            Guid archiveId,
            CreateRelationshipRequest request,
            IValidator<CreateRelationshipRequest> validator,
            PersonService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateRelationshipAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/places", async (Guid archiveId, int? skip, int? take, PlaceService service) =>
            Results.Ok(Page(await service.ListAsync(archiveId), skip, take)));
        archives.MapPost("/places", async (Guid archiveId, CreatePlaceRequest request, IValidator<CreatePlaceRequest> validator, PlaceService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/organizations", async (Guid archiveId, OrganizationService service) =>
            Results.Ok(await service.ListAsync(archiveId)));
        archives.MapPost("/organizations", async (
            Guid archiveId,
            CreateOrganizationRequest request,
            IValidator<CreateOrganizationRequest> validator,
            OrganizationService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/events", async (Guid archiveId, int? skip, int? take, LifeEventService service) =>
            Results.Ok(Page(await service.ListAsync(archiveId), skip, take)));
        archives.MapGet("/events/anchors", async (Guid archiveId, LifeEventService service) =>
            Results.Ok(await service.ListAnchorsAsync(archiveId)));
        archives.MapPost("/events", async (Guid archiveId, CreateLifeEventRequest request, IValidator<CreateLifeEventRequest> validator, LifeEventService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPut("/events/{eventId:guid}", async (
            Guid archiveId,
            Guid eventId,
            UpdateLifeEventRequest request,
            IValidator<UpdateLifeEventRequest> validator,
            LifeEventService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var updated = await service.UpdateAsync(archiveId, eventId, request);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapDelete("/events/{eventId:guid}", async (Guid archiveId, Guid eventId, LifeEventService service) =>
        {
            var deleted = await service.DeleteAsync(archiveId, eventId);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/timeline", async (Guid archiveId, LifeEventService service) =>
            Results.Ok(await service.TimelineAsync(archiveId)));

        archives.MapGet("/beliefs", async (Guid archiveId, BeliefService service) =>
            Results.Ok(await service.ListCurrentAsync(archiveId)));
        archives.MapPost("/beliefs", async (Guid archiveId, CreateBeliefRequest request, IValidator<CreateBeliefRequest> validator, BeliefService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/beliefs/{id:guid}/evolve", async (
            Guid archiveId,
            Guid id,
            EvolveBeliefRequest request,
            IValidator<EvolveBeliefRequest> validator,
            BeliefService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var belief = await service.EvolveAsync(archiveId, id, request);
            return belief is null ? Results.NotFound() : Results.Ok(belief);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/beliefs/{id:guid}/history", async (Guid archiveId, Guid id, BeliefService service) =>
            Results.Ok(await service.ListHistoryAsync(archiveId, id)));

        archives.MapGet("/goals", async (Guid archiveId, GoalService service) =>
            Results.Ok(await service.ListAsync(archiveId)));
        archives.MapPost("/goals", async (Guid archiveId, CreateGoalRequest request, IValidator<CreateGoalRequest> validator, GoalService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPut("/goals/{id:guid}", async (Guid archiveId, Guid id, UpdateGoalRequest request, GoalService service) =>
        {
            var goal = await service.UpdateAsync(archiveId, id, request);
            return goal is null ? Results.NotFound() : Results.Ok(goal);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/memories", async (
            Guid archiveId,
            int? skip,
            int? take,
            int? decade,
            Guid? personId,
            Guid? placeId,
            string? topic,
            string? mediaType,
            string? sort,
            MemoryService service) =>
        {
            var listed = await service.ListAsync(archiveId);
            var filtered = ArchiveBrowser.Apply(listed, decade, personId, placeId, topic, mediaType, sort);
            return Results.Ok(Page(filtered, skip, take));
        });
        archives.MapGet("/memories/{id:guid}", async (Guid archiveId, Guid id, MemoryService service) =>
        {
            var detail = await service.GetDetailAsync(archiveId, id);
            return detail is null ? Results.NotFound() : Results.Ok(detail);
        });
        archives.MapPost("/memories", async (Guid archiveId, CreateMemoryRequest request, IValidator<CreateMemoryRequest> validator, MemoryService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/memories/recordings", async (
            Guid archiveId,
            HttpRequest http,
            IValidator<CreateMemoryRequest> validator,
            MemoryService service,
            CancellationToken ct) =>
        {
            var form = http.HasFormContentType ? await http.ReadFormAsync(ct) : null;
            var file = form?.Files.GetFile("file");
            if (file is null || file.Length is <= 0 or > RecordingFormats.MaxBytes)
                return Results.BadRequest(new { error = "Audio file must be between 1 byte and 25 MB." });
            if (RecordingFormats.Resolve(file.FileName, file.ContentType) is not { } format)
                return Results.BadRequest(new { error = $"Audio must be {RecordingFormats.Supported}." });

            var name = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
            if (name.Length == 0) name = "recording" + format.Extension;
            var title = form!["title"].ToString().Trim();
            if (title.Length == 0) title = Path.GetFileNameWithoutExtension(name).Trim();
            if (title.Length == 0) title = "Recording";
            var request = new CreateMemoryRequest(title, $"Recording imported from “{name}”.");
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });

            await using var stream = file.OpenReadStream();
            return Results.Ok(await service.ImportRecordingAsync(archiveId, request, name, format, stream, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).DisableAntiforgery();
        archives.MapGet("/memories/{id:guid}/recordings/{recordingId:guid}", async (
            Guid archiveId, Guid id, Guid recordingId, MemoryService service, CancellationToken ct) =>
            await service.OpenRecordingAsync(archiveId, id, recordingId, ct) is { } recording
                ? Results.Stream(recording.Content, recording.ContentType, enableRangeProcessing: true)
                : Results.NotFound());
        archives.MapPut("/memories/{id:guid}", async (
            Guid archiveId,
            Guid id,
            UpdateMemoryRequest request,
            IValidator<UpdateMemoryRequest> validator,
            MemoryService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var memory = await service.UpdateAsync(archiveId, id, request);
            return memory is null ? Results.NotFound() : Results.Ok(memory);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapDelete("/memories/{id:guid}", async (Guid archiveId, Guid id, StoryDeletionService deletion, CancellationToken ct) =>
            await deletion.DeleteAsync(archiveId, id, ct) is { } deleted ? Results.Ok(deleted) : Results.NotFound())
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/memories/deleted", async (Guid archiveId, StoryDeletionService deletion, CancellationToken ct) =>
            Results.Ok(await deletion.ListAsync(archiveId, ct)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/memories/{id:guid}/restore", async (Guid archiveId, Guid id, StoryDeletionService deletion, CancellationToken ct) =>
            await deletion.RestoreAsync(archiveId, id, ct)
                ? Results.NoContent()
                : Results.NotFound(new { error = "That story can no longer be restored." }))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/memories/{id:guid}/suggestions", async (
            Guid archiveId,
            Guid id,
            bool? ai,
            MemorySuggestionService suggestions,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await suggestions.SuggestAsync(archiveId, id, ai ?? true, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/memories/{id:guid}/suggestions/accept", async (
            Guid archiveId,
            Guid id,
            AcceptMemorySuggestionsRequest request,
            IValidator<AcceptMemorySuggestionsRequest> validator,
            MemorySuggestionService suggestions) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await suggestions.AcceptAsync(archiveId, id, request));
            }
            catch (InvalidOperationException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/memories/merge", async (
            Guid archiveId,
            MergeMemoriesRequest request,
            IValidator<MergeMemoriesRequest> validator,
            MemorySuggestionService suggestions) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await suggestions.MergeAsync(archiveId, request));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/conversations", async (Guid archiveId, int? skip, int? take, ConversationService service) =>
            Results.Ok(Page(await service.ListAsync(archiveId), skip, take)));
        archives.MapPost("/conversations", async (Guid archiveId, CreateConversationRequest request, IValidator<CreateConversationRequest> validator, ConversationService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapGet("/conversations/{id:guid}", async (Guid archiveId, Guid id, ConversationService service) =>
        {
            var c = await service.GetAsync(archiveId, id);
            return c is null ? Results.NotFound() : Results.Ok(c);
        });
        archives.MapPost("/conversations/{id:guid}/start", async (Guid archiveId, Guid id, ConversationService service) =>
        {
            var c = await service.StartAsync(archiveId, id);
            return c is null ? Results.NotFound() : Results.Ok(c);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapPost("/conversations/{id:guid}/turns", async (Guid archiveId, Guid id, AddTurnRequest request, IValidator<AddTurnRequest> validator, ConversationService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var c = await service.AddTurnAsync(archiveId, id, request);
            return c is null ? Results.NotFound() : Results.Ok(c);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/conversations/{id:guid}/next-question", async (Guid archiveId, Guid id, ConversationService service, CancellationToken ct) =>
        {
            var next = await service.NextQuestionAsync(archiveId, id, ct);
            return next is null ? Results.NotFound() : Results.Ok(next);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapPost("/conversations/{id:guid}/complete", async (Guid archiveId, Guid id, CompleteConversationRequest request, ConversationService service) =>
        {
            var c = await service.CompleteAsync(archiveId, id, request);
            return c is null ? Results.NotFound() : Results.Ok(c);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/conversations/{id:guid}/abandon", async (Guid archiveId, Guid id, ConversationService service) =>
        {
            var c = await service.AbandonAsync(archiveId, id);
            return c is null ? Results.NotFound() : Results.Ok(c);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/conversations/{id:guid}/prompting-media", async (
            Guid archiveId,
            Guid id,
            SetPromptingMediaRequest request,
            ConversationService service) =>
        {
            var conversation = await service.SetPromptingMediaAsync(archiveId, id, request.MediaAssetId);
            return conversation is null ? Results.NotFound() : Results.Ok(conversation);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/conversations/{id:guid}/process", async (
            Guid archiveId,
            Guid id,
            ClaimsPrincipal user,
            CuriosityEngine engine,
            StoryShareService shares,
            CancellationToken ct) =>
        {
            var result = await engine.ProcessInterviewAsync(archiveId, id, ct);
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var suggestions = await shares.SuggestSharesAsync(userId, archiveId, null, ct);
            return Results.Ok(result with { ShareSuggestions = suggestions });
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/conversations/{id:guid}/save-story", async (
            Guid archiveId,
            Guid id,
            SaveSessionStoryRequest? request,
            ClaimsPrincipal user,
            SessionStoryService stories,
            IServiceScopeFactory scopes,
            CancellationToken ct) =>
        {
            var result = await stories.SaveAsync(archiveId, id, request?.Force ?? false, ct);
            if (result is null) return Results.NotFound();
            // Enrich in a fresh scope so extraction never delays the end-card HTTP response.
            if (result.Saved)
            {
                var enrichArchive = archiveId;
                var enrichConversation = id;
                var enrichUser = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        scope.ServiceProvider.GetRequiredService<AiAccessService>().ActAs(enrichUser);
                        var enrich = scope.ServiceProvider.GetRequiredService<SessionStoryService>();
                        await enrich.EnrichSavedStoryAsync(enrichArchive, enrichConversation, CancellationToken.None);
                    }
                    catch
                    {
                        /* best-effort; Memory already landed */
                    }
                });
            }
            return Results.Ok(result);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);


        archives.MapGet("/coverage", async (Guid archiveId, CuriosityEngine engine, CancellationToken ct) =>
            Results.Ok(await engine.ComputeCoverageAsync(archiveId, ct)));
        // #55 — missing decades / thin topics with Next prompts
        archives.MapGet("/coverage/prompts", async (Guid archiveId, CuriosityEngine engine, CancellationToken ct) =>
            Results.Ok(await engine.GetCoveragePromptsAsync(archiveId, ct)));
        archives.MapPost("/coverage/prompts/refresh", async (Guid archiveId, CuriosityEngine engine, CancellationToken ct) =>
            Results.Ok(await engine.RefreshCoveragePromptsAsync(archiveId, ct)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/curiosity/photo-interview", async (
            Guid archiveId,
            string? pass,
            bool? cognitiveSupport,
            string? exclude,
            string? hint,
            CuriosityEngine engine) =>
        {
            var excludeIds = ParseGuids(exclude);
            return Results.Ok(await engine.PlanPhotoInterviewAsync(
                archiveId, pass, cognitiveSupport ?? false, excludeIds, hint));
        });

        archives.MapGet("/gaps", async (Guid archiveId, KnowledgeGapService service) =>
            Results.Ok(await service.ListOpenAsync(archiveId)));
        archives.MapGet("/gaps/queue", async (Guid archiveId, KnowledgeGapService service) =>
            Results.Ok(await service.GetQueueAsync(archiveId)));
        archives.MapGet("/gaps/{id:guid}", async (Guid archiveId, Guid id, KnowledgeGapService service) =>
        {
            var gap = await service.GetAsync(archiveId, id);
            return gap is null ? Results.NotFound() : Results.Ok(gap);
        });
        archives.MapPost("/gaps/{id:guid}/resolve", async (Guid archiveId, Guid id, KnowledgeGapService service) =>
        {
            var gap = await service.ResolveAsync(archiveId, id);
            return gap is null ? Results.NotFound() : Results.Ok(gap);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/gaps/{id:guid}/defer", async (Guid archiveId, Guid id, DeferGapRequest? request, KnowledgeGapService service) =>
        {
            var gap = await service.DeferAsync(archiveId, id, request?.Deferred ?? true);
            return gap is null ? Results.NotFound() : Results.Ok(gap);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/gaps/{id:guid}/reminder", async (Guid archiveId, Guid id, ScheduleGapReminderRequest request, KnowledgeGapService service) =>
        {
            try
            {
                var gap = await service.ScheduleReminderAsync(archiveId, id, request.ReminderAt);
                return gap is null ? Results.NotFound() : Results.Ok(gap);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/gaps/{id:guid}/start", async (Guid archiveId, Guid id, KnowledgeGapService service) =>
        {
            var start = await service.StartInterviewAsync(archiveId, id);
            return start is null ? Results.NotFound() : Results.Ok(start);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/gaps/reminders/process", async (
            Guid archiveId,
            HttpContext http,
            KnowledgeGapService service) =>
        {
            var user = http.User;
            var userId = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? user.FindFirst("sub")?.Value;
            var email = user.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value
                ?? user.FindFirst("email")?.Value;
            return Results.Ok(await service.ProcessDueRemindersAsync(archiveId, userId, email));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/facts", async (Guid archiveId, string? status, FactReviewService service) =>
            Results.Ok(await service.ListAsync(archiveId, status)));
        archives.MapPost("/facts/{id:guid}/review", async (Guid archiveId, Guid id, ReviewFactRequest request, FactReviewService service) =>
        {
            var fact = await service.ReviewAsync(archiveId, id, request);
            return fact is null ? Results.NotFound() : Results.Ok(fact);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/documents", async (Guid archiveId, DocumentService service) =>
            Results.Ok(await service.ListAsync(archiveId)));
        archives.MapPost("/documents", async (
            Guid archiveId,
            CreateDocumentRequest request,
            IValidator<CreateDocumentRequest> validator,
            DocumentService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.CreateAsync(archiveId, request));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/search", async (
            Guid archiveId,
            SearchRequest request,
            ClaimsPrincipal user,
            IValidator<SearchRequest> validator,
            SemanticSearchService service,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            return Results.Ok(await service.SearchAsync(archiveId, request, userId, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ViewerAccessFilter);

        archives.MapPost("/search/ask", async (
            Guid archiveId,
            AskArchiveRequest request,
            IValidator<AskArchiveRequest> validator,
            SemanticSearchService service,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.AskAsync(archiveId, request, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ViewerAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);

        archives.MapGet("/narratives", async (Guid archiveId, NarrativeService service) =>
            Results.Ok(await service.ListAsync(archiveId)));
        archives.MapPost("/narratives/generate", async (
            Guid archiveId,
            GenerateNarrativeRequest request,
            IValidator<GenerateNarrativeRequest> validator,
            NarrativeService service,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            return Results.Ok(await service.GenerateAsync(archiveId, request, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapGet("/narratives/{id:guid}", async (Guid archiveId, Guid id, NarrativeService service) =>
        {
            var n = await service.GetAsync(archiveId, id);
            return n is null ? Results.NotFound() : Results.Ok(n);
        });

        // #53 — generative chapter / this-week story drafts (accept → Narrative + Evidence)
        archives.MapGet("/story-drafts/clusters", async (Guid archiveId, StoryDraftService drafts, CancellationToken ct) =>
            Results.Ok(await drafts.ListClustersAsync(archiveId, ct)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/story-drafts/this-week/available", async (Guid archiveId, StoryDraftService drafts, CancellationToken ct) =>
            Results.Ok(new { available = await drafts.HasRecentMaterialAsync(archiveId, ct) }))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/story-drafts/chapter", async (
            Guid archiveId,
            DraftChapterRequest request,
            IValidator<DraftChapterRequest> validator,
            StoryDraftService drafts,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await drafts.DraftChapterAsync(archiveId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapPost("/story-drafts/this-week", async (Guid archiveId, StoryDraftService drafts, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await drafts.DraftThisWeekAsync(archiveId, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapPost("/story-drafts/accept", async (
            Guid archiveId,
            AcceptStoryDraftRequest request,
            IValidator<AcceptStoryDraftRequest> validator,
            StoryDraftService drafts,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await drafts.AcceptAsync(archiveId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/kid-retellings/draft", async (
            Guid archiveId,
            KidRetellingDraftRequest request,
            IValidator<KidRetellingDraftRequest> validator,
            KidFriendlyRetellingService retellings,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await retellings.DraftAsync(archiveId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);
        archives.MapPost("/kid-retellings/accept", async (
            Guid archiveId,
            AcceptKidRetellingRequest request,
            IValidator<AcceptKidRetellingRequest> validator,
            KidFriendlyRetellingService retellings,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await retellings.AcceptAsync(archiveId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapGet("/media", async (Guid archiveId, MediaService service) =>
            Results.Ok(await service.ListAsync(archiveId)));
        archives.MapPost("/media/sync", async (Guid archiveId, int? year, PhotoLibraryService libraries, MediaService service) =>
        {
            var connected = await libraries.SyncConnectedAsync(archiveId, new MediaSearchQuery(Year: year, Take: 40));
            if (connected.Count > 0) return Results.Ok(connected);
            return Results.Ok(await service.SyncFromProviderAsync(archiveId, new MediaSearchQuery(Year: year, Take: 20)));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/media/import", async (Guid archiveId, ImportMediaRequest request, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ImportAsync(archiveId, request.ExternalId, request.Title, request.Url, request.CapturedAt, request.Provider, request.Description, request.LocationLabel)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/media/upload", async (Guid archiveId, HttpRequest http, string? provider, PhotoLibraryService libraries, CancellationToken ct) =>
        {
            if (!http.HasFormContentType)
                return Results.BadRequest(new { error = "Expected multipart form photos." });
            var form = await http.ReadFormAsync(ct);
            var kind = Enum.TryParse<StoryTime.Domain.Enums.MediaProviderKind>(provider, true, out var parsed)
                ? parsed
                : StoryTime.Domain.Enums.MediaProviderKind.Local;
            if (string.Equals(provider, "ApplePhotos", StringComparison.OrdinalIgnoreCase)
                || string.Equals(provider, "apple", StringComparison.OrdinalIgnoreCase))
                kind = StoryTime.Domain.Enums.MediaProviderKind.ApplePhotos;
            var files = new List<(string FileName, string ContentType, byte[] Bytes)>();
            foreach (var file in form.Files)
            {
                if (file.Length <= 0 || file.Length > 12 * 1024 * 1024) continue;
                await using var stream = file.OpenReadStream();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                files.Add((file.FileName ?? "photo.jpg", file.ContentType ?? "application/octet-stream", ms.ToArray()));
            }
            return Results.Ok(await libraries.UploadAsync(archiveId, files, kind, ct));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).DisableAntiforgery();
        archives.MapGet("/media/{mediaId:guid}/content", async (Guid archiveId, Guid mediaId, PhotoLibraryService libraries, CancellationToken ct) =>
        {
            var content = await libraries.GetContentAsync(archiveId, mediaId, ct);
            if (content is null) return Results.NotFound();
            return Results.File(content.Value.Bytes, content.Value.ContentType, content.Value.FileName);
        });

        // #54 — photo vision / metadata suggestions (accept before writing Life Graph links)
        archives.MapPost("/media/{mediaId:guid}/infer", async (
            Guid archiveId,
            Guid mediaId,
            PhotoInferenceService inference,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await inference.InferAsync(archiveId, mediaId, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/media/infer/accept", async (
            Guid archiveId,
            AcceptPhotoInferenceRequest request,
            IValidator<AcceptPhotoInferenceRequest> validator,
            PhotoInferenceService inference,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            try
            {
                return Results.Ok(await inference.AcceptAsync(archiveId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapGet("/media/libraries", async (Guid archiveId, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ListAsync(archiveId)));
        archives.MapPost("/media/libraries/immich", async (Guid archiveId, ConnectImmichRequest request, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ConnectImmichAsync(archiveId, request)))
            .AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapPost("/media/libraries/local", async (Guid archiveId, ConnectLocalLibraryRequest request, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ConnectLocalAsync(archiveId, request)))
            .AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapPost("/media/libraries/apple", async (Guid archiveId, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ConnectAppleAsync(archiveId)))
            .AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapPost("/media/libraries/{provider}/test", async (Guid archiveId, string provider, PhotoLibraryService libraries) =>
        {
            var dto = await libraries.TestAsync(archiveId, provider);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapDelete("/media/libraries/{provider}", async (Guid archiveId, string provider, PhotoLibraryService libraries) =>
        {
            var ok = await libraries.DisconnectAsync(archiveId, provider);
            return ok ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapPost("/media/libraries/google/picker", async (
            Guid archiveId,
            ClaimsPrincipal user,
            HttpRequest http,
            string? returnUrl,
            PhotoLibraryService libraries) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var redirect = $"{http.Scheme}://{http.Host}/api/auth/google-photos/callback";
            var safeReturn = string.IsNullOrWhiteSpace(returnUrl) || !returnUrl.StartsWith('/') ? "/settings#photos" : returnUrl;
            return Results.Ok(await libraries.StartGooglePickerAsync(archiveId, userId, redirect, safeReturn));
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);
        archives.MapPost("/media/libraries/google/import", async (Guid archiveId, string? sessionId, PhotoLibraryService libraries) =>
            Results.Ok(await libraries.ImportGooglePickedAsync(archiveId, sessionId)))
            .AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter);

        archives.MapPost("/speech/transcribe", async (
            Guid archiveId,
            Guid? conversationId,
            IFormFile file,
            ISpeechToTextProvider stt,
            ConversationService conversations,
            CancellationToken ct) =>
        {
            if (file.Length <= 0 || file.Length > 25 * 1024 * 1024)
                return Results.BadRequest(new { error = "Audio file must be between 1 byte and 25 MB." });
            var ext = Path.GetExtension(file.FileName ?? "");
            var contentType = file.ContentType ?? "";
            var typeBare = contentType.Split(';', 2)[0].Trim();
            var extOk = AllowedAudioExtensions.Contains(ext);
            var typeOk = string.IsNullOrWhiteSpace(typeBare) || AllowedAudioContentTypes.Contains(typeBare);
            if (!extOk && !typeOk)
                return Results.BadRequest(new { error = "Audio must be wav, mp3, m4a, webm, or ogg." });

            await using var stream = file.OpenReadStream();
            var text = await stt.TranscribeAsync(stream, file.FileName ?? "audio.wav", ct);
            if (conversationId is Guid cid)
            {
                var updated = await conversations.ApplyTranscriptAsync(archiveId, cid, text, ct);
                if (updated is null)
                    return Results.NotFound(new { error = "Conversation not found." });
                return Results.Ok(new { archiveId, conversationId = cid, transcript = text, conversation = updated });
            }
            return Results.Ok(new { archiveId, transcript = text });
        }).DisableAntiforgery().AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);

        archives.MapPost("/speech/synthesize", async (
            Guid archiveId,
            SynthesizeSpeechRequest request,
            IValidator<SynthesizeSpeechRequest> validator,
            ITextToSpeechProvider tts,
            CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(request, ct);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var bytes = await tts.SynthesizeAsync(request.Text, request.Voice, ct);
            if (bytes is null || bytes.Length == 0)
                return Results.NoContent();
            // edge-tts returns MP3; mislabeling as WAV breaks playback on iOS WebKit.
            var (contentType, fileName) = DetectSpeechAudioFormat(bytes);
            return Results.File(bytes, contentType, fileName);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);

        archives.MapPost("/interview/livekit-token", async (
            Guid archiveId,
            LiveKitTokenRequest request,
            StoryTime.Infrastructure.LiveKit.ILiveKitTokenService liveKit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!liveKit.IsEnabled)
                return Results.Json(new LiveKitConnectionDto(false, "", "", "", ""), statusCode: StatusCodes.Status200OK);

            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? http.User.FindFirstValue("sub")
                ?? "anonymous";
            var displayName = http.User.FindFirstValue("display_name")
                ?? http.User.Identity?.Name
                ?? userId;
            var authHeader = http.Request.Headers.Authorization.ToString();
            var bearer = authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? authHeader["Bearer ".Length..].Trim()
                : null;

            var dto = liveKit.CreateInterviewToken(
                archiveId,
                request.ConversationId,
                userId,
                displayName,
                request.Pass,
                bearer);
            return dto is null
                ? Results.Json(new LiveKitConnectionDto(false, "", "", "", ""))
                : Results.Ok(dto);
        }).AddEndpointFilter(ArchiveAccessFilters.ContributeAccessFilter).AddEndpointFilter(AiAccessFilter.RequireAi);

        archives.MapGet("/export", async (Guid archiveId, ExportService service, CancellationToken ct) =>
        {
            var json = await service.ExportJsonAsync(archiveId, ct);
            return Results.Text(json, "application/json");
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);
        archives.MapGet("/export/zip", (Guid archiveId, HttpContext http, ExportService service, CancellationToken ct) =>
            ZipDownload.Stream(
                http,
                output => service.WriteZipAsync(archiveId, output, ct),
                $"storytime-archive-{archiveId:N}.zip")).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);

        archives.MapGet("/memoir", async (
            Guid archiveId,
            string? memoryIds,
            string? personIds,
            int? decade,
            string? topic,
            MemoirService service,
            CancellationToken ct) =>
        {
            try
            {
                var scope = MemoirService.ParseScope(memoryIds, personIds, decade, topic);
                var doc = await service.BuildAsync(archiveId, scope, ct);
                return Results.Ok(doc);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);

        archives.MapGet("/memoir.pdf", async (
            Guid archiveId,
            string? memoryIds,
            string? personIds,
            int? decade,
            string? topic,
            MemoirService service,
            CancellationToken ct) =>
        {
            try
            {
                var scope = MemoirService.ParseScope(memoryIds, personIds, decade, topic);
                var bytes = await service.GeneratePdfAsync(archiveId, scope, ct);
                return Results.File(bytes, "application/pdf", $"memoir-{archiveId:N}.pdf");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);

        archives.MapGet("/memoir/print", async (
            Guid archiveId,
            string? memoryIds,
            string? personIds,
            int? decade,
            string? topic,
            MemoirService service,
            CancellationToken ct) =>
        {
            try
            {
                var scope = MemoirService.ParseScope(memoryIds, personIds, decade, topic);
                var html = await service.GeneratePrintHtmlAsync(archiveId, scope, ct);
                return Results.Content(html, "text/html; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).AddEndpointFilter(ArchiveAccessFilters.OwnerAccessFilter);

        return app;
    }

    /// <summary>Sniff TTS payload so clients get a MIME WebKit can decode (edge-tts is MP3).</summary>
    private static (string ContentType, string FileName) DetectSpeechAudioFormat(byte[] bytes)
    {
        if (bytes.Length >= 4)
        {
            // RIFF....WAVE
            if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F')
                return ("audio/wav", "speech.wav");
            // ID3 or MPEG frame sync
            if ((bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3')
                || (bytes[0] == 0xff && (bytes[1] & 0xe0) == 0xe0))
                return ("audio/mpeg", "speech.mp3");
            // Ogg
            if (bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S')
                return ("audio/ogg", "speech.ogg");
        }

        return ("audio/mpeg", "speech.mp3");
    }

    /// <summary>Optional skip/take paging (defaults: skip 0, take 200, max take 500).</summary>
    private static IReadOnlyList<T> Page<T>(IReadOnlyList<T> items, int? skip, int? take)
    {
        var s = Math.Max(0, skip ?? 0);
        var t = Math.Clamp(take ?? 200, 1, 500);
        if (s == 0 && items.Count <= t) return items;
        return items.Skip(s).Take(t).ToList();
    }

    private static IReadOnlyCollection<Guid> ParseGuids(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return [];
        var ids = new List<Guid>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var id))
                ids.Add(id);
        }
        return ids;
    }
}
