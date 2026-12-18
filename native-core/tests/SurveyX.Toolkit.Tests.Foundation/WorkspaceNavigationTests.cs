using SurveyX.Toolkit.Presentation;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class WorkspaceNavigationTests
{
    [Fact]
    public void RoutesAreUniqueAndSearchFindsToolsAndPages()
    {
        Assert.Equal(15, WorkspaceRoutes.All.Length);
        Assert.Equal(15, WorkspaceRoutes.All.Select(r => r.Id).Distinct().Count());
        Assert.Contains(WorkspaceRoutes.Search("coordinate conversion"), r => r.Id == WorkspaceRoutes.Engineering);
        Assert.Contains(WorkspaceRoutes.Search("traverse"), r => r.Id == "tools/traverse");
        Assert.Contains(WorkspaceRoutes.Search("sign in"), r => r.Id == WorkspaceRoutes.Account);
        Assert.Contains(WorkspaceRoutes.Search("theme"), r => r.Id == WorkspaceRoutes.Settings);
        Assert.Contains(WorkspaceRoutes.Search("file picker"), r => r.Id == WorkspaceRoutes.Diagnostics);
        Assert.Empty(WorkspaceRoutes.Search("unknown-tool"));
        Assert.Empty(WorkspaceRoutes.Search(new string('x', 257)));
    }

    [Fact]
    public void OpensKnownRoutesReusesTabsAndEnforcesCapacity()
    {
        var nav = new WorkspaceNavigation(3);
        Assert.True(nav.Open(WorkspaceRoutes.Workspace));
        Assert.True(nav.Open(WorkspaceRoutes.Jobs));
        Assert.True(nav.Open(WorkspaceRoutes.Workspace));
        Assert.Equal(3, nav.OpenTabs.Length);
        Assert.Equal(WorkspaceRoutes.Workspace, nav.Active);
        Assert.False(nav.Open(WorkspaceRoutes.Settings));
        Assert.False(nav.Open("https://evil.example"));
        Assert.Equal(WorkspaceRoutes.Workspace, nav.Active);
    }

    [Fact]
    public void BackForwardAndNewBranchWork()
    {
        var nav = new WorkspaceNavigation();
        nav.Open(WorkspaceRoutes.Tools);
        nav.Open(WorkspaceRoutes.Jobs);
        Assert.True(nav.Back());
        Assert.Equal(WorkspaceRoutes.Tools, nav.Active);
        Assert.True(nav.Forward());
        Assert.Equal(WorkspaceRoutes.Jobs, nav.Active);
        Assert.True(nav.Back());
        Assert.True(nav.Open(WorkspaceRoutes.Help));
        Assert.False(nav.CanGoForward);
        Assert.Equal(WorkspaceRoutes.Help, nav.Active);
    }

    [Fact]
    public void ClosingActiveTabReturnsToPreviousAndKeepsHome()
    {
        var nav = new WorkspaceNavigation();
        nav.Open(WorkspaceRoutes.Tools);
        nav.Open(WorkspaceRoutes.Jobs);
        Assert.True(nav.Close(WorkspaceRoutes.Jobs));
        Assert.Equal(WorkspaceRoutes.Tools, nav.Active);
        Assert.False(nav.Close(WorkspaceRoutes.Home));
        Assert.False(nav.Close(WorkspaceRoutes.Jobs));
        Assert.True(nav.Close(WorkspaceRoutes.Tools));
        Assert.Equal(WorkspaceRoutes.Home, nav.Active);
        Assert.Single(nav.OpenTabs);
    }

    [Fact]
    public void ClosingInactiveTabDoesNotChangeSelection()
    {
        var nav = new WorkspaceNavigation();
        nav.Open(WorkspaceRoutes.Tools);
        nav.Open(WorkspaceRoutes.Help);
        nav.Open(WorkspaceRoutes.Jobs);
        Assert.True(nav.Close(WorkspaceRoutes.Help));
        Assert.Equal(WorkspaceRoutes.Jobs, nav.Active);
        Assert.True(nav.Back());
        Assert.Equal(WorkspaceRoutes.Tools, nav.Active);
    }

    [Fact]
    public void HistoryIsBounded()
    {
        var nav = new WorkspaceNavigation();
        for (var i = 0; i < 100; i++)
            nav.Open(i % 2 == 0 ? WorkspaceRoutes.Tools : WorkspaceRoutes.Home);
        int backs = 0;
        while (nav.Back()) backs++;
        Assert.Equal(31, backs);
    }
}
