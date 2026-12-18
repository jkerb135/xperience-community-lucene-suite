using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class ContactGroupReaderTests
{
    // Bug: blank names reach the rules, a contact in many groups makes an unbounded set, or a visitor without a contact or a failed lookup
    // gets groups (or an exception) instead of none.
    [Fact]
    public void Get_DropsBlankNames_CapsTheCount_AndIsEmptyWithoutAContactOrOnFailure()
    {
        string[] loaded = ["", "  ", .. Enumerable.Range(0, 60).Select(i => $"group{i:00}")];

        var groups = new StubGroups(7, loaded).Get();

        Assert.Equal(ContactGroupReader.MaxGroups, groups.Count);
        Assert.Contains("group00", groups);
        Assert.DoesNotContain("group59", groups);
        Assert.Empty(new StubGroups(null, loaded).Get());
        Assert.Empty(new StubGroups(7, null).Get());
    }

    // Bug: an editor previewing a page sees contact group rules fire for their own contact.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Get_InPreview_IsEmpty(bool isPreview, bool hasGroups)
    {
        var http = new HttpContextAccessor { HttpContext = RuleSearchTests.PreviewContext(isPreview) };

        Assert.Equal(hasGroups, new StubGroups(7, ["vip"], http).Get().Count > 0);
    }
}
