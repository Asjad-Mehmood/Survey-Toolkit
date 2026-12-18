using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class WebWorkspacePolicyTests
{
    [Fact]
    public void WorkspaceRoutesAreFixedAndOnlyTrustedHttpsCanRemainEmbedded()
    {
        Assert.Equal("https://www.surveyxdigital.com/app", WebWorkspacePolicy.EntryFor("excel-to-kml").AbsoluteUri);
        Assert.Equal("/traverse/app", WebWorkspacePolicy.PathFor("traverse"));
        Assert.Equal("/slope-calculation/app", WebWorkspacePolicy.PathFor("slope"));
        Assert.Null(WebWorkspacePolicy.PathFor("auto-draft"));
        Assert.True(WebWorkspacePolicy.CanNavigate("https://auth.surveyxdigital.com/login"));
        foreach (string bad in new[] { "http://www.surveyxdigital.com/app", "https://www.surveyxdigital.com.evil.test/app",
            "https://www.surveyxdigital.com:123/app", "https://user@www.surveyxdigital.com/app",
            "https://www.surveyxdigital.com./app", "file:///C:/test", "javascript:alert(1)",
            "https://www.surveyxdigital.com/api/toolkit/handoff?code=secret",
            "https://www.surveyxdigital.com/api/toolkit/%68andoff?code=secret" })
            Assert.False(WebWorkspacePolicy.CanNavigate(bad));
    }

    [Fact]
    public void HandoffMustBeExactAndCannotBeReopenedOrExported()
    {
        string url = "https://www.surveyxdigital.com/api/toolkit/handoff?code=" + new string('a', 64);
        Assert.True(WebWorkspacePolicy.IsOneUseHandoff(url));
        Assert.False(WebWorkspacePolicy.IsOneUseHandoff(url + "&next=/app"));
        Assert.False(WebWorkspacePolicy.IsOneUseHandoff(url + "#fragment"));
        Assert.False(WebWorkspacePolicy.CanNavigate(url));
        Assert.False(WebWorkspacePolicy.CanOpenExternal(url));
        Assert.False(WebWorkspacePolicy.IsExportSource(url));
        Assert.False(WebWorkspacePolicy.IsOneUseHandoff(url.Replace("www.surveyxdigital.com", "auth.surveyxdigital.com")));
        Assert.True(WebWorkspacePolicy.IsExportSource("blob:https://www.surveyxdigital.com/fixture"));
        Assert.False(WebWorkspacePolicy.IsExportSource("blob:https://evil.test/fixture"));
        Assert.Equal(".kmz", WebWorkspacePolicy.ExportExtension(@"C:\Downloads\survey.KMZ"));
        Assert.Null(WebWorkspacePolicy.ExportExtension("survey.csv.exe"));
        Assert.Null(WebWorkspacePolicy.ExportExtension("file.exe"));
    }
}
