using FluentAssertions;

namespace StoryTime.Web.Tests;

public class FamiliesMobileLayoutTests
{
    [Fact]
    public void Families_member_and_invite_markup_uses_safe_text_classes()
    {
        var root = WebContentRoot.Find();
        var feed = File.ReadAllText(Path.Combine(root, "Components", "Pages", "FamilyFeed.razor"));
        var families = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Families.razor"));
        var memories = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Memories.razor"));
        var invite = File.ReadAllText(Path.Combine(root, "Components", "Pages", "FamilyInvite.razor"));

        feed.Should().Contain("family-member__name");
        feed.Should().Contain("family-member__meta");
        feed.Should().Contain("family-member__actions");
        feed.Should().Contain("invite-form");
        feed.Should().Contain("invite-form__role");
        families.Should().Contain("family-member__name");
        memories.Should().Contain("share-toolbar");
        memories.Should().Contain("share-sheet__actions");
        memories.Should().Contain("audience-badge");
        memories.Should().Contain("share-sheet");
        memories.Should().Contain("share-trigger");
        invite.Should().Contain("invite-accept__actions");
        invite.Should().Contain("family-member__name");
        invite.Should().Contain("family-member__meta");
    }

    [Fact]
    public void Families_mobile_css_stacks_invite_role_share_with_touch_targets()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain("/* Stack invite / role / share controls with touch spacing (#30). */");
        css.Should().Contain(".family-member__name");
        css.Should().Contain("overflow-wrap: anywhere");
        css.Should().Contain("text-overflow: ellipsis");

        var marker = ".share-toolbar,\n    .share-sheet__actions,\n    .family-member__actions";
        css.Should().Contain(marker);
        var idx = css.IndexOf(marker, StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var preceding = css[Math.Max(0, idx - 220)..idx];
        preceding.Should().Contain("@media (max-width: 720px)");

        var block = css[idx..(idx + 420)];
        block.Should().Contain("grid-template-columns: 1fr");
        block.Should().Contain("min-height: 44px");
        css.Should().Contain(".memory-head .audience-badge");
    }

    [Fact]
    public void Audience_badge_does_not_grow_and_truncates_reliably()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));

        // Pill owns ellipsis as inline-block (not flex container).
        var badgeIdx = css.IndexOf(".audience-badge {", StringComparison.Ordinal);
        badgeIdx.Should().BeGreaterThan(0);
        var badgeEnd = css.IndexOf('}', badgeIdx);
        badgeEnd.Should().BeGreaterThan(badgeIdx);
        var badgeBlock = css[badgeIdx..(badgeEnd + 1)];
        badgeBlock.Should().Contain("display: inline-block");
        badgeBlock.Should().Contain("overflow: hidden");
        badgeBlock.Should().Contain("text-overflow: ellipsis");
        badgeBlock.Should().Contain("white-space: nowrap");
        badgeBlock.Should().Contain("min-width: 0");
        badgeBlock.Should().NotContain("display: inline-flex");

        // In memory-head flex row, badge may shrink but must not grow.
        css.Should().Contain(".memory-head .audience-badge");
        var flexIdx = css.IndexOf(".memory-head .audience-badge", StringComparison.Ordinal);
        var flexBlock = css[flexIdx..(flexIdx + 120)];
        flexBlock.Should().Contain("flex: 0 1 auto");
        flexBlock.Should().NotContain("flex: 1 1 auto");

        css.Should().Contain(".share-trigger");
        css.Should().Contain(".family-member__actions .linkish:last-child");
    }
}
