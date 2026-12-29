using FluentValidation;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Common;

namespace StoryTime.Application.Validation;

public sealed class AuthRegisterRequestValidator : AbstractValidator<AuthRegisterRequest>
{
    public AuthRegisterRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(32)
            .Matches("^[a-zA-Z0-9_]+$")
            .WithMessage("Username may only contain letters, numbers, and underscores.");
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Phone)
            .NotEmpty()
            .MinimumLength(7)
            .MaximumLength(20)
            .Matches("^[0-9+().\\-\\s]+$")
            .WithMessage("Phone number format is invalid.");
        RuleFor(x => x.Password).NotEmpty().MinimumLength(10).MaximumLength(128);
    }
}

public sealed class AuthLoginRequestValidator : AbstractValidator<AuthLoginRequest>
{
    public AuthLoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
    }
}

public sealed class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequest>
{
    public ConfirmEmailRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2048);
    }
}

public sealed class ResendConfirmationRequestValidator : AbstractValidator<ResendConfirmationRequest>
{
    public ResendConfirmationRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(10).MaximumLength(128);
    }
}

public sealed class ExternalExchangeRequestValidator : AbstractValidator<ExternalExchangeRequest>
{
    public ExternalExchangeRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(512);
    }
}

public sealed class CreateArchiveRequestValidator : AbstractValidator<CreateArchiveRequest>
{
    public CreateArchiveRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.SubjectDisplayName).MaximumLength(200);
    }
}

public sealed class CreatePersonRequestValidator : AbstractValidator<CreatePersonRequest>
{
    public CreatePersonRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateLifeEventRequestValidator : AbstractValidator<CreateLifeEventRequest>
{
    public CreateLifeEventRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
        RuleFor(x => x.Significance).InclusiveBetween(1, 10).When(x => x.Significance.HasValue);
    }
}

public sealed class UpdateLifeEventRequestValidator : AbstractValidator<UpdateLifeEventRequest>
{
    public UpdateLifeEventRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
        RuleFor(x => x.Significance).InclusiveBetween(1, 10).When(x => x.Significance.HasValue);
    }
}

public sealed class SearchRequestValidator : AbstractValidator<SearchRequest>
{
    private static readonly HashSet<string> Scopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "archive", "family", "media", "documents"
    };

    public SearchRequestValidator()
    {
        RuleFor(x => x.Query).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Take).InclusiveBetween(1, 100);
        RuleFor(x => x.Scope)
            .Must(s => string.IsNullOrWhiteSpace(s) || Scopes.Contains(s.Trim()))
            .WithMessage("Scope must be archive, family, media, or documents.");
        RuleFor(x => x.EntityType).MaximumLength(50);
        RuleFor(x => x.Decade)
            .InclusiveBetween(1800, 2100)
            .When(x => x.Decade.HasValue);
    }
}

public sealed class AskArchiveRequestValidator : AbstractValidator<AskArchiveRequest>
{
    public AskArchiveRequestValidator()
    {
        RuleFor(x => x.Question).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Take).InclusiveBetween(1, 40);
    }
}

public sealed class GenerateNarrativeRequestValidator : AbstractValidator<GenerateNarrativeRequest>
{
    public GenerateNarrativeRequestValidator()
    {
        RuleFor(x => x.Kind).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Audience).MaximumLength(200);
        RuleFor(x => x.Focus).MaximumLength(200);
    }
}

public sealed class CreateConversationRequestValidator : AbstractValidator<CreateConversationRequest>
{
    public CreateConversationRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
    }
}

public sealed class AddTurnRequestValidator : AbstractValidator<AddTurnRequest>
{
    public AddTurnRequestValidator()
    {
        RuleFor(x => x.Role).NotEmpty().Must(r => r is "user" or "assistant")
            .WithMessage("Role must be user or assistant.");
        RuleFor(x => x.Content).NotEmpty().MaximumLength(50_000);
    }
}

public sealed class CreateBeliefRequestValidator : AbstractValidator<CreateBeliefRequest>
{
    public CreateBeliefRequestValidator()
    {
        RuleFor(x => x.Topic).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Statement).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Confidence).InclusiveBetween(0, 1);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
    }
}

public sealed class EvolveBeliefRequestValidator : AbstractValidator<EvolveBeliefRequest>
{
    public EvolveBeliefRequestValidator()
    {
        RuleFor(x => x.NewStatement).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Confidence).InclusiveBetween(0, 1);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
    }
}

public sealed class CreateMemoryRequestValidator : AbstractValidator<CreateMemoryRequest>
{
    public CreateMemoryRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(50_000);
        RuleFor(x => x.EmotionalTone).MaximumLength(100);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
    }
}

public sealed class UpdateMemoryRequestValidator : AbstractValidator<UpdateMemoryRequest>
{
    public UpdateMemoryRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Year).InclusiveBetween(1000, 3000).When(x => x.Year.HasValue);
        RuleForEach(x => x.AddPersonNames).MaximumLength(200).When(x => x.AddPersonNames is not null);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(50_000).When(x => x.Content is not null);
    }
}

public sealed class CreatePlaceRequestValidator : AbstractValidator<CreatePlaceRequest>
{
    public CreatePlaceRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Locality).MaximumLength(200);
        RuleFor(x => x.Region).MaximumLength(200);
        RuleFor(x => x.Country).MaximumLength(200);
    }
}

public sealed class CreateDocumentRequestValidator : AbstractValidator<CreateDocumentRequest>
{
    public CreateDocumentRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Kind).MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(4000);
        RuleFor(x => x.StorageUri)
            .MaximumLength(2000)
            .Must(uri => SafeUri.IsAllowed(uri))
            .WithMessage("StorageUri must be http(s) or a relative storage path.");
    }
}

public sealed class CreateFamilyRequestValidator : AbstractValidator<CreateFamilyRequest>
{
    public CreateFamilyRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class FamilyInviteRequestValidator : AbstractValidator<FamilyInviteRequest>
{
    public FamilyInviteRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Role).NotEmpty().MaximumLength(50)
            .Must(r => r is "Viewer" or "Contributor" or "viewer" or "contributor")
            .WithMessage("Role must be Viewer or Contributor.");
    }
}

public sealed class CreateOrganizationRequestValidator : AbstractValidator<CreateOrganizationRequest>
{
    public CreateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Kind).MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(4000);
    }
}

public sealed class CreateGoalRequestValidator : AbstractValidator<CreateGoalRequest>
{
    public CreateGoalRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Description).MaximumLength(4000);
    }
}

public sealed class CreateRelationshipRequestValidator : AbstractValidator<CreateRelationshipRequest>
{
    public CreateRelationshipRequestValidator()
    {
        RuleFor(x => x.FromPersonId).NotEmpty();
        RuleFor(x => x.ToPersonId).NotEmpty();
        RuleFor(x => x.Type).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Label).MaximumLength(200);
    }
}

public sealed class SynthesizeSpeechRequestValidator : AbstractValidator<SynthesizeSpeechRequest>
{
    public SynthesizeSpeechRequestValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(5000);
        RuleFor(x => x.Voice).MaximumLength(100);
    }
}

public sealed class FirstRunCompleteRequestValidator : AbstractValidator<FirstRunCompleteRequest>
{
    public FirstRunCompleteRequestValidator()
    {
        RuleFor(x => x.SubjectName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.BirthYear)
            .InclusiveBetween(1880, DateTime.UtcNow.Year)
            .When(x => x.BirthYear.HasValue);
        RuleFor(x => x.Topics).Must(t => t is null || t.Count <= 3)
            .WithMessage("Pick up to three topics.");
        RuleForEach(x => x.Family).ChildRules(m =>
        {
            m.RuleFor(x => x.Name).MaximumLength(200);
            m.RuleFor(x => x.Relation).MaximumLength(64);
        }).When(x => x.Family is not null);
    }
}


public sealed class DraftChapterRequestValidator : AbstractValidator<DraftChapterRequest>
{
    public DraftChapterRequestValidator()
    {
        RuleFor(x => x.Title).MaximumLength(300).When(x => x.Title is not null);
        RuleFor(x => x.ClusterKey).MaximumLength(120).When(x => x.ClusterKey is not null);
        RuleFor(x => x.MemoryIds).Must(ids => ids is null || ids.Count <= 40)
            .WithMessage("Select at most 40 memories for a chapter draft.");
    }
}

public sealed class AcceptStoryDraftRequestValidator : AbstractValidator<AcceptStoryDraftRequest>
{
    public AcceptStoryDraftRequestValidator()
    {
        RuleFor(x => x.Kind).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(100_000);
        RuleFor(x => x.SourceMemoryIds).NotNull().Must(ids => ids.Count is >= 1 and <= 40)
            .WithMessage("A draft must cite between 1 and 40 source memories.");
    }
}

public sealed class AcceptPhotoInferenceRequestValidator : AbstractValidator<AcceptPhotoInferenceRequest>
{
    public AcceptPhotoInferenceRequestValidator()
    {
        RuleFor(x => x.MediaAssetId).NotEmpty();
        RuleFor(x => x.Year).InclusiveBetween(1800, 2100).When(x => x.AcceptDate && x.Year.HasValue);
        RuleFor(x => x.Month).InclusiveBetween(1, 12).When(x => x.Month.HasValue);
        RuleFor(x => x.Day).InclusiveBetween(1, 31).When(x => x.Day.HasValue);
        RuleFor(x => x.PlaceLabel).MaximumLength(200).When(x => x.PlaceLabel is not null);
        RuleFor(x => x.LinkPersonIds).Must(ids => ids is null || ids.Count <= 20);
        RuleFor(x => x.CreatePersonNames).Must(names => names is null || names.Count <= 10);
    }
}

public sealed class FamilySafeSummaryRequestValidator : AbstractValidator<FamilySafeSummaryRequest>
{
    public FamilySafeSummaryRequestValidator()
    {
        RuleFor(x => x.SourceEntityType).NotEmpty().MaximumLength(40);
        RuleFor(x => x.SourceEntityId).NotEmpty();
    }
}

public sealed class AcceptMemorySuggestionsRequestValidator : AbstractValidator<AcceptMemorySuggestionsRequest>
{
    public AcceptMemorySuggestionsRequestValidator()
    {
        RuleFor(x => x.Title).MaximumLength(300).When(x => x.Title is not null);
        RuleFor(x => x.ThemeTags).Must(t => t is null || t.Count <= 8);
        RuleFor(x => x.AddPersonNames).Must(n => n is null || n.Count <= 20);
        RuleFor(x => x.Year).InclusiveBetween(1800, 2100).When(x => x.Year.HasValue);
    }
}

public sealed class MergeMemoriesRequestValidator : AbstractValidator<MergeMemoriesRequest>
{
    public MergeMemoriesRequestValidator()
    {
        RuleFor(x => x.PrimaryMemoryId).NotEmpty();
        RuleFor(x => x.SecondaryMemoryId).NotEmpty()
            .Must((req, id) => id != req.PrimaryMemoryId)
            .WithMessage("Pick two different memories to merge.");
        RuleFor(x => x.CombinedTitle).MaximumLength(300).When(x => x.CombinedTitle is not null);
    }
}

public sealed class KidRetellingDraftRequestValidator : AbstractValidator<KidRetellingDraftRequest>
{
    public KidRetellingDraftRequestValidator()
    {
        RuleFor(x => x.SourceEntityType).NotEmpty().MaximumLength(40)
            .Must(t => IsMemoryOrNarrative(t))
            .WithMessage("Source must be a Memory or Narrative.");
        RuleFor(x => x.SourceEntityId).NotEmpty();
        RuleFor(x => x.AgeBand).NotEmpty().MaximumLength(40)
            .Must(a => NormalizeAge(a) is not null)
            .WithMessage("Age band must be YoungChild or OlderKid.");
    }

    static bool IsMemoryOrNarrative(string? type)
    {
        var t = type?.Trim().ToLowerInvariant();
        return t is "memory" or "narrative";
    }

    internal static string? NormalizeAge(string? band) =>
        band?.Trim().ToLowerInvariant() switch
        {
            "youngchild" or "young" or "little" or "preschool" => "YoungChild",
            "olderkid" or "older" or "schoolage" or "school-age" => "OlderKid",
            _ => null
        };
}

public sealed class AcceptKidRetellingRequestValidator : AbstractValidator<AcceptKidRetellingRequest>
{
    public AcceptKidRetellingRequestValidator()
    {
        RuleFor(x => x.SourceEntityType).NotEmpty().MaximumLength(40);
        RuleFor(x => x.SourceEntityId).NotEmpty();
        RuleFor(x => x.AgeBand).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(100_000);
        RuleFor(x => x.SimplificationNotes).Must(n => n is null || n.Count <= 20);
    }
}

