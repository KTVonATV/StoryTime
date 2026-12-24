using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// #57: clicking "Ask your archive" writes the question into the URL. That re-runs
/// OnParametersSetAsync, and the plain-search pass used to replace the answer panel with
/// plain search rows. The URL now carries mode=ask and the auto-run honours it.
/// </summary>
public class SearchAskUrlSyncTests
{
    static string Search() =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Search.razor"));

    static string Between(string src, string start, string end)
    {
        var a = src.IndexOf(start, StringComparison.Ordinal);
        a.Should().BeGreaterThanOrEqualTo(0, $"'{start}' should exist");
        var b = src.IndexOf(end, a, StringComparison.Ordinal);
        b.Should().BeGreaterThan(a);
        return src[a..b];
    }

    [Fact]
    public void SyncUrl_records_ask_mode_in_the_query_string()
    {
        var sync = Between(Search(), "void SyncUrl(string q)", "Task SwitchToArchive");
        sync.Should().Contain("mode == \"ask\" ? \"&mode=ask\" : \"\"");
        sync.Should().Contain("{modeQs}");
    }

    [Fact]
    public void Page_reads_mode_from_the_query_string()
    {
        var page = Search();
        page.Should().Contain("[SupplyParameterFromQuery(Name = \"mode\")]");
        var hydrate = Between(page, "void HydrateFromUrl()", "static string NormalizeScope");
        hydrate.Should().Contain("ModeFromUrl");
        hydrate.Should().Contain("mode = urlMode;");
    }

    [Fact]
    public void Auto_run_after_url_change_keeps_the_ask_answer_instead_of_plain_search()
    {
        var run = Between(Search(), "async Task RunIfReadyAsync()", "string RunKey(");
        var askGuard = run.IndexOf("if (mode == \"ask\")", StringComparison.Ordinal);
        var plainSearch = run.IndexOf("await RunSearch();", StringComparison.Ordinal);
        askGuard.Should().BeGreaterThanOrEqualTo(0);
        plainSearch.Should().BeGreaterThan(askGuard, "the ask guard must run before the plain search");
        run.Should().Contain("if (ranKey == RunKey(\"ask\")) return;");
        run.Should().Contain("await AskArchive();");
    }

    [Fact]
    public void Answer_panel_is_still_rendered_from_askResult()
    {
        var page = Search();
        page.Should().Contain("else if (askResult is not null)");
        page.Should().Contain("search-ask__answer");
        page.Should().Contain("search-ask__sources");
    }

    [Fact]
    public void Results_list_dedupes_by_entity_id_and_shows_the_session_date()
    {
        // #73: same-title sessions are distinct rows (no title collapse); the session date is shown
        // through LocalTime, and only true same-id duplicates are collapsed.
        var razor = Search();
        razor.Should().Contain("VisibleHits => SearchResultDisplay.DistinctHits(hits)");
        razor.Should().Contain("<LocalTime Value=\"sessionAt\" />");
        razor.Should().NotContain("CollapseConversationTitles");
    }
}
