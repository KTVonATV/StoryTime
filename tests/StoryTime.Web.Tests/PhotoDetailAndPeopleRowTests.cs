using FluentAssertions;

namespace StoryTime.Web.Tests;

public class PhotoDetailAndPeopleRowTests
{
    static string Web(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { WebContentRoot.Find() }.Concat(parts).ToArray()));

    [Fact]
    public void Media_rows_link_to_the_photo_detail_view()
    {
        var media = Web("Components", "Pages", "MediaPage.razor");
        media.Should().Contain("class=\"media-row__link\" href=\"@($\"/media?id={m.Id:D}\")\"");
        // The detail section (with the suggestions panel) is driven by the same ?id= query.
        media.Should().Contain("[SupplyParameterFromQuery(Name = \"id\")]");
        media.Should().Contain("<PhotoInferencePanel");
    }

    [Fact]
    public void Photo_suggestions_always_show_a_People_row()
    {
        var panel = Web("Components", "Shared", "PhotoInferencePanel.razor");
        panel.Should().Contain("<h4>People</h4>");
        panel.Should().Contain("photo-inference-panel__people-empty");
        panel.Should().Contain("No people suggested");
    }

    [Fact]
    public void Place_suggestion_shows_where_it_came_from()
    {
        var panel = Web("Components", "Shared", "PhotoInferencePanel.razor");
        panel.Should().Contain("photo-inference-panel__source");
    }
}
