using System.Text.RegularExpressions;
using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// #56 QA 12-09 (note 12130): typing into "Summary for family" showed the literal text
/// <c>sheetExcerpt</c> (Memories share sheet) and <c>shareExcerpt</c> (interview wrap-up).
/// The parents passed <c>Excerpt="sheetExcerpt"</c>; for a <c>string</c> component parameter
/// Razor treats a quoted attribute as a literal, so the child's textarea was bound to that text.
/// </summary>
public class FamilySafeShareExcerptBindingTests
{
    static readonly Regex ComponentTag = new(@"<([A-Z]\w+)\b([^>]*?)/?>", RegexOptions.Singleline | RegexOptions.Compiled);
    static readonly Regex QuotedAttribute = new(@"\b(\w+)=""([^""@][^""]*)""", RegexOptions.Compiled);

    [Fact]
    public void Family_safe_share_panel_receives_the_excerpt_field_as_an_expression()
    {
        var root = WebContentRoot.Find();
        foreach (var page in new[] { "Memories.razor", "Interview.razor" })
        {
            var razor = File.ReadAllText(Path.Combine(root, "Components", "Pages", page));
            var tags = Regex.Matches(razor, @"<FamilySafeSharePanel\b.*?/>", RegexOptions.Singleline);
            tags.Count.Should().BeGreaterThan(0, $"{page} hosts the family-safe summary panel");
            foreach (Match tag in tags)
            {
                tag.Value.Should().NotMatchRegex(@"\bExcerpt=""[^@""]");
                tag.Value.Should().Contain("Excerpt=\"@");
                tag.Value.Should().Contain("ExcerptChanged=");
            }
        }
    }

    [Fact]
    public void No_string_component_parameter_is_passed_a_bare_field_name_as_a_literal()
    {
        var componentsDir = Path.Combine(WebContentRoot.Find(), "Components");
        var stringParams = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(componentsDir, "*.razor", SearchOption.AllDirectories))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var names = Regex.Matches(File.ReadAllText(file),
                    @"\[Parameter[^\]]*\]\s*public\s+(?:required\s+)?string\??\s+(\w+)\s*\{")
                .Select(m => m.Groups[1].Value)
                .ToHashSet(StringComparer.Ordinal);
            if (names.Count > 0) stringParams[name] = names;
        }
        stringParams.Should().ContainKey("FamilySafeSharePanel");

        var problems = new List<string>();
        foreach (var file in Directory.EnumerateFiles(componentsDir, "*.razor", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (Match tag in ComponentTag.Matches(source))
            {
                if (!stringParams.TryGetValue(tag.Groups[1].Value, out var names)) continue;
                foreach (Match attr in QuotedAttribute.Matches(tag.Groups[2].Value))
                {
                    var param = attr.Groups[1].Value;
                    var value = attr.Groups[2].Value;
                    if (!names.Contains(param)) continue;
                    // A bare identifier (e.g. "sheetExcerpt") renders as that literal text.
                    if (Regex.IsMatch(value, @"^[a-z_]\w*(\.\w+)*$"))
                        problems.Add($"{Path.GetFileName(file)}: <{tag.Groups[1].Value} {param}=\"{value}\"> is a literal; use {param}=\"@{value}\"");
                }
            }
        }

        problems.Should().BeEmpty();
    }
}
