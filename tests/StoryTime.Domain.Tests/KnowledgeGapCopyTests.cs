using FluentAssertions;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class KnowledgeGapCopyTests
{
    [Fact]
    public void Sparse_domain_relationships_is_plain_language()
    {
        KnowledgeGapCopy.SparseDomainTopic("relationships").Should().Be("Your closest relationships");
        KnowledgeGapCopy.SparseDomainTopic("relationships")
            .Should().NotContain("Sparse")
            .And.NotContain("domain:");
    }

    [Theory]
    [InlineData("Sparse domain: relationships", "Your closest relationships")]
    [InlineData("sparse domain: people", "People in your life")]
    [InlineData("Life transitions & milestones", "Life transitions & milestones")]
    [InlineData("Underrepresented decade: 1990s", "Underrepresented decade: 1990s")]
    public void HumanizeTopic_rewrites_legacy_sparse_prefix(string input, string expected) =>
        KnowledgeGapCopy.HumanizeTopic(input).Should().Be(expected);

    [Fact]
    public void Domain_phrase_fits_mid_sentence()
    {
        KnowledgeGapCopy.DomainPhrase("relationships").Should().Be("your closest relationships");
        var description = $"You've shared less about {KnowledgeGapCopy.DomainPhrase("relationships")} so far (13%).";
        description.Should().NotContain("Sparse");
        description.Should().Contain("your closest relationships");
    }
}
