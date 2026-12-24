using System.Net;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

/// <summary>
/// Builds a keepsake memoir (preview DTO, QuestPDF, print HTML) from privately owned memories.
/// </summary>
public class MemoirService
{
    public const string PremiumNoteText =
        "Keepsake memoir — included with your Stories archive for now. Premium print and binding options coming soon.";

    private static int _licenseConfigured;

    private readonly IArchiveRepository _archives;
    private readonly IMemoryRepository _memories;
    private readonly IPersonRepository _people;
    private readonly ILifeEventRepository _events;
    private readonly IConversationRepository _conversations;
    private readonly IMediaAssetRepository _media;

    public MemoirService(
        IArchiveRepository archives,
        IMemoryRepository memories,
        IPersonRepository people,
        ILifeEventRepository events,
        IConversationRepository conversations,
        IMediaAssetRepository media)
    {
        _archives = archives;
        _memories = memories;
        _people = people;
        _events = events;
        _conversations = conversations;
        _media = media;
    }

    public static MemoirScopeRequest ParseScope(string? memoryIds, string? personIds, int? decade, string? topic) =>
        new(ParseGuidCsv(memoryIds), ParseGuidCsv(personIds), decade, string.IsNullOrWhiteSpace(topic) ? null : topic.Trim());

    public async Task<MemoirDocumentDto> BuildAsync(Guid archiveId, MemoirScopeRequest? scope = null, CancellationToken ct = default)
    {
        scope ??= new MemoirScopeRequest();
        var archive = await _archives.GetByIdAsync(archiveId, ct)
            ?? throw new InvalidOperationException("Archive not found.");

        var people = await _people.ListAsync(archiveId, ct);
        var peopleById = people.ToDictionary(p => p.Id);
        var events = await _events.ListAsync(archiveId, ct);
        var eventsById = events.ToDictionary(e => e.Id);
        var conversations = await _conversations.ListAsync(archiveId, ct);
        var conversationsById = conversations.ToDictionary(c => c.Id);
        var media = await _media.ListAsync(archiveId, ct);
        var mediaById = media.ToDictionary(m => m.Id);

        // Default "All stories" = memories owned by this archive (ListAsync).
        // Outbound StoryShare does not transfer ownership; shared-but-owned memories stay included.
        var all = await _memories.ListAsync(archiveId, ct);
        var selectedExplicitly = scope.MemoryIds is { Count: > 0 };
        IEnumerable<Memory> query = all;

        if (selectedExplicitly)
        {
            var wanted = scope.MemoryIds!.ToHashSet();
            query = query.Where(m => wanted.Contains(m.Id));
        }

        if (scope.PersonIds is { Count: > 0 })
        {
            var personSet = scope.PersonIds.ToHashSet();
            query = query.Where(m => m.PersonIds.Any(personSet.Contains)
                || (m.RelatedEventId is Guid eid
                    && eventsById.TryGetValue(eid, out var ev)
                    && ev.ParticipantIds.Any(personSet.Contains)));
        }

        if (scope.Decade is int decade)
        {
            var decadeStart = decade - (decade % 10);
            query = query.Where(m => DecadeOf(m) == decadeStart);
        }

        if (!string.IsNullOrWhiteSpace(scope.Topic))
        {
            var topic = scope.Topic.Trim();
            query = query.Where(m =>
                m.Title.Contains(topic, StringComparison.OrdinalIgnoreCase)
                || m.Content.Contains(topic, StringComparison.OrdinalIgnoreCase)
                || (m.EmotionalTone?.Contains(topic, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var ordered = query
            .OrderBy(m => DecadeOf(m) ?? int.MaxValue)
            .ThenBy(m => m.RememberedPeriod?.Start ?? DateOnly.MaxValue)
            .ThenBy(m => m.CreatedAt)
            .ToList();

        var chapters = new List<MemoirChapterDto>(ordered.Count);
        foreach (var memory in ordered)
        {
            var names = memory.PersonIds
                .Where(peopleById.ContainsKey)
                .Select(id => peopleById[id].DisplayName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var photos = ResolvePhotos(memory, eventsById, conversationsById, mediaById);
            chapters.Add(new MemoirChapterDto(
                memory.Id,
                memory.Title,
                memory.Content,
                memory.RememberedPeriod?.ToString(),
                DecadeOf(memory),
                memory.EmotionalTone,
                names,
                photos));
        }

        var toc = chapters
            .Select(c => new MemoirTocEntryDto(c.Title, c.PeriodLabel, c.Decade))
            .ToList();

        var subject = string.IsNullOrWhiteSpace(archive.SubjectDisplayName)
            ? archive.Name
            : archive.SubjectDisplayName!;

        return new MemoirDocumentDto(
            archive.Id,
            subject,
            archive.Name,
            DateTimeOffset.UtcNow,
            DescribeScope(scope, chapters.Count, selectedExplicitly),
            chapters.Count == 0,
            toc,
            chapters,
            PremiumNoteText);
    }

    public async Task<byte[]> GeneratePdfAsync(Guid archiveId, MemoirScopeRequest? scope = null, CancellationToken ct = default)
    {
        EnsureLicense();
        var doc = await BuildAsync(archiveId, scope, ct);
        if (doc.IsEmpty)
            throw new InvalidOperationException("No stories to include in this memoir. Record with Aria, then try again.");

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(1.4f, Unit.Inch);
                page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Grey.Darken3));
                page.Content().Element(c => ComposeTitlePage(c, doc));
            });

            container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(1.1f, Unit.Inch);
                page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Grey.Darken3));
                page.Header().Element(h => ComposeRunningHeader(h, doc));
                page.Footer().AlignCenter().Text(t =>
                {
                    t.Span("Page ");
                    t.CurrentPageNumber();
                });
                page.Content().Element(c => ComposeToc(c, doc));
            });

            foreach (var chapter in doc.Chapters)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.Letter);
                    page.Margin(1.1f, Unit.Inch);
                    page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Grey.Darken3).LineHeight(1.35f));
                    page.Header().Element(h => ComposeRunningHeader(h, doc));
                    page.Footer().AlignCenter().Text(t =>
                    {
                        t.Span("Page ");
                        t.CurrentPageNumber();
                    });
                    page.Content().Element(c => ComposeChapter(c, chapter));
                });
            }
        }).GeneratePdf();
    }

    public async Task<string> GeneratePrintHtmlAsync(Guid archiveId, MemoirScopeRequest? scope = null, CancellationToken ct = default)
    {
        var doc = await BuildAsync(archiveId, scope, ct);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"/><title>");
        sb.Append(WebUtility.HtmlEncode(doc.SubjectName));
        sb.Append(" — Memoir</title>");
        sb.Append(
"""
<style>
  :root { color-scheme: light; }
  body { font-family: Georgia, 'Times New Roman', serif; color: #1c2430; margin: 0; background: #f6f3ee; }
  .sheet { max-width: 42rem; margin: 0 auto; padding: 2.5rem 1.5rem 4rem; background: #fffef9; min-height: 100vh; }
  h1, h2, h3 { font-weight: 600; letter-spacing: 0.01em; }
  .muted { color: #667085; }
  .title-page { text-align: center; padding: 4rem 1rem 3rem; page-break-after: always; }
  .title-page h1 { font-size: 2.2rem; margin: 0.4rem 0 0.6rem; }
  .toc { page-break-after: always; }
  .toc ol { padding-left: 1.25rem; }
  .toc li { margin: 0.35rem 0; }
  .chapter { page-break-before: always; padding-top: 0.5rem; }
  .chapter:first-of-type { page-break-before: auto; }
  .chapter h2 { margin-bottom: 0.25rem; }
  .meta { font-size: 0.92rem; margin-bottom: 1rem; }
  .body { white-space: pre-wrap; line-height: 1.55; font-size: 1.05rem; }
  .photo { border: 1px dashed #b7c0cc; border-radius: 0.5rem; padding: 1rem; margin: 1rem 0; background: #f4f7fb; }
  .photo strong { display: block; }
  .actions { position: sticky; top: 0; background: rgba(246,243,238,0.95); padding: 0.75rem 1rem; display: flex; gap: 0.75rem; justify-content: flex-end; border-bottom: 1px solid #e4e1da; }
  .actions button { font: inherit; padding: 0.45rem 0.9rem; border-radius: 0.45rem; border: 1px solid #c9c3b8; background: #1c2430; color: #fff; cursor: pointer; }
  @media print {
    body { background: #fff; }
    .actions { display: none !important; }
    .sheet { max-width: none; margin: 0; padding: 0; background: #fff; }
    .title-page, .toc, .chapter { page-break-after: always; }
    .chapter { page-break-before: always; }
  }
</style>
</head>
<body>
<div class="actions"><button type="button" onclick="window.print()">Print</button></div>
<div class="sheet">
""");
        sb.Append("<section class=\"title-page\">");
        sb.Append("<p class=\"muted\">A Life Story</p>");
        sb.Append("<h1>").Append(WebUtility.HtmlEncode(doc.SubjectName)).Append("</h1>");
        sb.Append("<p class=\"muted\">").Append(WebUtility.HtmlEncode(doc.ScopeSummary)).Append("</p>");
        sb.Append("<p class=\"muted\">Generated ").Append(WebUtility.HtmlEncode(doc.GeneratedAt.ToString("MMMM d, yyyy"))).Append("</p>");
        sb.Append("<p class=\"muted\">").Append(WebUtility.HtmlEncode(doc.PremiumNote)).Append("</p>");
        sb.Append("</section>");

        sb.Append("<section class=\"toc\"><h2>Contents</h2>");
        if (doc.IsEmpty)
        {
            sb.Append("<p class=\"muted\">No stories matched this scope.</p>");
        }
        else
        {
            sb.Append("<ol>");
            foreach (var entry in doc.TableOfContents)
            {
                sb.Append("<li><strong>").Append(WebUtility.HtmlEncode(entry.Title)).Append("</strong>");
                if (!string.IsNullOrWhiteSpace(entry.PeriodLabel) || entry.Decade is not null)
                {
                    sb.Append(" <span class=\"muted\">");
                    if (!string.IsNullOrWhiteSpace(entry.PeriodLabel))
                        sb.Append(WebUtility.HtmlEncode(entry.PeriodLabel));
                    if (entry.Decade is int d)
                        sb.Append(string.IsNullOrWhiteSpace(entry.PeriodLabel) ? $"{d}s" : $" · {d}s");
                    sb.Append("</span>");
                }
                sb.Append("</li>");
            }
            sb.Append("</ol>");
        }
        sb.Append("</section>");

        foreach (var chapter in doc.Chapters)
        {
            sb.Append("<section class=\"chapter\">");
            sb.Append("<h2>").Append(WebUtility.HtmlEncode(chapter.Title)).Append("</h2>");
            sb.Append("<p class=\"meta muted\">");
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(chapter.PeriodLabel)) bits.Add(chapter.PeriodLabel!);
            if (chapter.Decade is int decade) bits.Add($"{decade}s");
            if (!string.IsNullOrWhiteSpace(chapter.EmotionalTone)) bits.Add(chapter.EmotionalTone!);
            if (chapter.PeopleNames.Count > 0) bits.Add(string.Join(", ", chapter.PeopleNames));
            sb.Append(WebUtility.HtmlEncode(string.Join(" · ", bits)));
            sb.Append("</p>");
            sb.Append("<div class=\"body\">").Append(WebUtility.HtmlEncode(chapter.Body)).Append("</div>");
            foreach (var photo in chapter.PhotoPlaceholders)
            {
                sb.Append("<div class=\"photo\"><strong>Photo</strong>");
                sb.Append("<span>").Append(WebUtility.HtmlEncode(photo.Title ?? "Linked photo")).Append("</span>");
                if (!string.IsNullOrWhiteSpace(photo.Caption))
                    sb.Append("<span class=\"muted\">").Append(WebUtility.HtmlEncode(photo.Caption)).Append("</span>");
                sb.Append("</div>");
            }
            sb.Append("</section>");
        }

        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static void ComposeTitlePage(IContainer container, MemoirDocumentDto doc)
    {
        container.AlignMiddle().AlignCenter().Column(col =>
        {
            col.Spacing(10);
            col.Item().AlignCenter().Text("A Life Story").FontSize(14).FontColor(Colors.Grey.Medium);
            col.Item().AlignCenter().Text(doc.SubjectName).FontSize(28).SemiBold().FontColor(Colors.Grey.Darken4);
            col.Item().AlignCenter().Text(doc.ScopeSummary).FontSize(12).FontColor(Colors.Grey.Darken1);
            col.Item().AlignCenter().Text($"Generated {doc.GeneratedAt:MMMM d, yyyy}").FontSize(11).FontColor(Colors.Grey.Medium);
            col.Item().PaddingTop(18).AlignCenter().Text(doc.PremiumNote).FontSize(10).Italic().FontColor(Colors.Grey.Medium);
        });
    }

    private static void ComposeRunningHeader(IContainer container, MemoirDocumentDto doc)
    {
        container.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingBottom(6)
            .Row(row =>
            {
                row.RelativeItem().Text(doc.SubjectName).FontSize(9).FontColor(Colors.Grey.Medium);
                row.ConstantItem(80).AlignRight().Text("Memoir").FontSize(9).FontColor(Colors.Grey.Medium);
            });
    }

    private static void ComposeToc(IContainer container, MemoirDocumentDto doc)
    {
        container.Column(col =>
        {
            col.Spacing(8);
            col.Item().Text("Contents").FontSize(20).SemiBold();
            if (doc.IsEmpty)
            {
                col.Item().Text("No stories matched this scope.").FontColor(Colors.Grey.Medium);
                return;
            }

            var index = 1;
            foreach (var entry in doc.TableOfContents)
            {
                var label = $"{index}. {entry.Title}";
                if (!string.IsNullOrWhiteSpace(entry.PeriodLabel))
                    label += $" — {entry.PeriodLabel}";
                else if (entry.Decade is int d)
                    label += $" — {d}s";
                col.Item().Text(label).FontSize(12);
                index++;
            }
        });
    }

    private static void ComposeChapter(IContainer container, MemoirChapterDto chapter)
    {
        container.Column(col =>
        {
            col.Spacing(8);
            col.Item().Text(chapter.Title).FontSize(18).SemiBold().FontColor(Colors.Grey.Darken4);
            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(chapter.PeriodLabel)) meta.Add(chapter.PeriodLabel!);
            if (chapter.Decade is int decade) meta.Add($"{decade}s");
            if (!string.IsNullOrWhiteSpace(chapter.EmotionalTone)) meta.Add(chapter.EmotionalTone!);
            if (chapter.PeopleNames.Count > 0) meta.Add(string.Join(", ", chapter.PeopleNames));
            if (meta.Count > 0)
                col.Item().Text(string.Join(" · ", meta)).FontSize(10).FontColor(Colors.Grey.Medium);

            col.Item().Text(chapter.Body).FontSize(11).LineHeight(1.4f);

            foreach (var photo in chapter.PhotoPlaceholders)
            {
                col.Item().Border(1).BorderColor(Colors.Grey.Lighten1).Background(Colors.Grey.Lighten4)
                    .Padding(10).Column(p =>
                    {
                        p.Item().Text("Photo placeholder").FontSize(9).FontColor(Colors.Grey.Medium);
                        p.Item().Text(photo.Title ?? "Linked photo").SemiBold();
                        if (!string.IsNullOrWhiteSpace(photo.Caption))
                            p.Item().Text(photo.Caption!).FontSize(10).FontColor(Colors.Grey.Darken1);
                    });
            }
        });
    }

    private static IReadOnlyList<MemoirPhotoPlaceholderDto> ResolvePhotos(
        Memory memory,
        IReadOnlyDictionary<Guid, LifeEvent> eventsById,
        IReadOnlyDictionary<Guid, Conversation> conversationsById,
        IReadOnlyDictionary<Guid, MediaAsset> mediaById)
    {
        var ids = new List<Guid>();
        if (memory.RelatedEventId is Guid eventId && eventsById.TryGetValue(eventId, out var ev))
            ids.AddRange(ev.MediaAssetIds);
        if (memory.SourceConversationId is Guid convId
            && conversationsById.TryGetValue(convId, out var conv)
            && conv.PromptingMediaAssetId is Guid mediaId)
            ids.Add(mediaId);

        return ids
            .Distinct()
            .Where(mediaById.ContainsKey)
            .Select(id =>
            {
                var m = mediaById[id];
                var caption = string.Join(" · ", new[] { m.LocationLabel, m.CapturedAt?.ToString("yyyy") }.Where(s => !string.IsNullOrWhiteSpace(s)));
                return new MemoirPhotoPlaceholderDto(m.Id, m.Title ?? "Photo", string.IsNullOrWhiteSpace(caption) ? null : caption);
            })
            .Take(4)
            .ToList();
    }

    private static string DescribeScope(MemoirScopeRequest scope, int count, bool selectedExplicitly)
    {
        var parts = new List<string>();
        if (selectedExplicitly)
            parts.Add(scope.MemoryIds!.Count == 1
                ? "1 selected story"
                : $"{scope.MemoryIds.Count} selected stories");
        else
            parts.Add("All privately owned stories");

        if (scope.PersonIds is { Count: > 0 })
            parts.Add($"{scope.PersonIds.Count} people");
        if (scope.Decade is int decade)
            parts.Add($"{decade - (decade % 10)}s");
        if (!string.IsNullOrWhiteSpace(scope.Topic))
            parts.Add($"topic “{scope.Topic.Trim()}”");

        parts.Add(count == 1 ? "1 chapter" : $"{count} chapters");
        return string.Join(" · ", parts);
    }

    private static int? DecadeOf(Memory memory)
    {
        var period = memory.RememberedPeriod;
        if (period?.Start is DateOnly start)
            return start.Year - (start.Year % 10);
        if (!string.IsNullOrWhiteSpace(period?.Label))
        {
            var label = period!.Label!;
            if (label.EndsWith('s') && int.TryParse(label.TrimEnd('s'), out var decadeLike) && decadeLike >= 1000)
                return decadeLike - (decadeLike % 10);
            if (int.TryParse(label, out var year) && year >= 1000)
                return year - (year % 10);
            if (label.Length >= 4 && int.TryParse(label[..4], out var y) && y >= 1000)
                return y - (y % 10);
        }
        return null;
    }

    private static IReadOnlyList<Guid>? ParseGuidCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;
        var ids = new List<Guid>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var id))
                ids.Add(id);
        }
        return ids.Count == 0 ? null : ids;
    }

    private static void EnsureLicense()
    {
        if (Interlocked.Exchange(ref _licenseConfigured, 1) == 1)
            return;
        QuestPDF.Settings.License = LicenseType.Community;
    }
}
