using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Presentation;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private static Style ResourceStyle(string key)
    {
        PreviewBootDiagnostics.Mark("Resolve style: " + key);
        return (Style)global::Microsoft.UI.Xaml.Application.Current.Resources[key];
    }

    private static TextBlock Text(string content, double size = 14, bool strong = false) =>
        new()
        {
            Text = content, FontSize = size,
            FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };

    private static TextBlock Secondary(string content) =>
        new() { Text = content, Style = ResourceStyle("SurveySecondaryTextStyle") };

    private static TextBlock Heading(string content) =>
        new() { Text = content, Style = ResourceStyle("SurveyTitleStyle"), TextWrapping = TextWrapping.Wrap };

    private static Border Card(UIElement content) =>
        new() { Child = content, Style = ResourceStyle("SurveyCardStyle") };

    private static Button Action(string label, Action action, bool primary = false)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        if (primary) button.Style = ResourceStyle("SurveyPrimaryButtonStyle");
        button.Click += (_, _) => action();
        return button;
    }

    private static StackPanel Section(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private static ScrollViewer Page(params UIElement[] children)
    {
        var stack = new StackPanel
        {
            Spacing = 20, MaxWidth = 1280, Padding = new Thickness(24, 18, 24, 28)
        };
        foreach (var child in children) stack.Children.Add(child);
        return new ScrollViewer
        {
            Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    private UIElement CreateView(WorkspaceRoute route) => route.Id switch
    {
        WorkspaceRoutes.Home => HomePage(),
        WorkspaceRoutes.Workspace => WorkspacePage(),
        WorkspaceRoutes.Tools => ToolsPage(),
        WorkspaceRoutes.Jobs => JobsPage(),
        WorkspaceRoutes.Account => new AccountPane(_accountHost),
        WorkspaceRoutes.Settings => SettingsPage(),
        WorkspaceRoutes.Help => HelpPage(),
        WorkspaceRoutes.Diagnostics => new DiagnosticsPane(this),
        _ => ToolPage(route)
    };

    private UIElement HomePage()
    {
        var heroTitle = Text("Start your survey workflow", 25, true);
        heroTitle.Style = ResourceStyle("SurveyHeroTextStyle");
        var heroDescription = Text("Explore tools or work with a synthetic point dataset.");
        heroDescription.Style = ResourceStyle("SurveyHeroTextStyle");
        var hero = new Border
        {
            Style = ResourceStyle("SurveyHeroStyle"),
            Child = Section(heroTitle, heroDescription, Action("Open sample workspace", () => OpenRoute(WorkspaceRoutes.Workspace)))
        };
        _catalogStatus = Secondary("Checking preview catalog…");
        AutomationProperties.SetLiveSetting(_catalogStatus, AutomationLiveSetting.Polite);
        return Page(
            Section(Heading("Home"), Secondary("Surveying and civil-engineering workspace")),
            hero,
            Card(Section(Text("Resume web workspace", 18, true),
                Secondary("Reopen the last web tool you chose. Private sign-in and unsaved page changes are not restored after exit."),
                Action("Reopen last web tool", () =>
                {
                    if (_webSession.LastTool is { } id) OpenRoute("tools/" + id);
                    else StatusText.Text = "No web workspace has been opened yet.";
                }))),
            Section(Text("Surveying tools", 20, true), _catalogStatus,
                Action("Refresh catalog", () => _ = RefreshCatalogAsync()), InventoryScanButton(), ReleaseCheckButton(), PackageStatusLabel(), ToolCards()),
            Card(Section(Text("Calculation engine", 18, true),
                Secondary("Run a synthetic 100,000-segment calculation using the C# engine and background job scheduler."),
                Action("Run calculation demo", () => { OpenRoute(WorkspaceRoutes.Jobs); if (_navigation.Active == WorkspaceRoutes.Jobs) _ = RunSampleAsync(); }, true))));
    }

    private UIElement ToolsPage() => Page(
        Section(Heading("Tools"), Secondary("Check installed tools and releases; downloads are staged without installation."), InventoryScanButton(), ReleaseCheckButton(), ReleaseCheckButton(true), PackageStatusLabel()),
        ToolCards());

    private UIElement ToolCards()
    {
        var cards = ModuleCatalog.BuiltIn.Select(module =>
        {
            var icon = new SymbolIcon { Symbol = module.Capability switch
            {
                ModuleCapability.WebWorkspace => Symbol.World,
                ModuleCapability.CadManagement => Symbol.Repair,
                _ => Symbol.Folder
            }, HorizontalAlignment = HorizontalAlignment.Left };
            var content = Section(icon, Text(module.DisplayName, 17, true),
                Secondary(CapabilityText(module.Capability)),
                InventoryLabel(module.Id), ReleaseLabel(module.Id),
                Action("Open workspace", () => OpenRoute(module.EntryRoute)));
            return Card(content);
        }).ToArray();
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        foreach (var card in cards) grid.Children.Add(card);
        int currentColumns = 0;
        void Layout(double width)
        {
            int columns = width >= 880 ? 3 : width >= 560 ? 2 : 1;
            if (columns == currentColumns) return;
            currentColumns = columns;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < (cards.Length + columns - 1) / columns; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < cards.Length; i++)
            {
                Grid.SetColumn(cards[i], i % columns);
                Grid.SetRow(cards[i], i / columns);
            }
        }
        Layout(0);
        grid.SizeChanged += (_, args) => Layout(args.NewSize.Width);
        return grid;
    }

    private static string CapabilityText(ModuleCapability value) => value switch
    {
        ModuleCapability.WebWorkspace => "Web workspace",
        ModuleCapability.CompanionApp => "Standalone companion",
        ModuleCapability.CadManagement => "AutoCAD integration",
        _ => "Native engine"
    };

    private UIElement ToolPage(WorkspaceRoute route)
    {
        var module = ModuleCatalog.BuiltIn.Single(m => m.EntryRoute == route.Id);
        if (module.Capability == ModuleCapability.WebWorkspace)
            return new WebWorkspacePane(this, _accountHost, _webSession, module.Id, module.DisplayName,
                Section(InventoryLabel(module.Id), InventoryScanButton(), ReleaseLabel(module.Id), ReleaseCheckButton(),
                    ReleaseCheckButton(true), StagePackageButton(module.Id), CancelPackageButton(), PackageStatusLabel(),
                    Secondary("Downloads are staged only; installation is disabled."),
                    new HyperlinkButton { Content = "SurveyX documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") }),
                () => OpenRoute(WorkspaceRoutes.Account));
        return Page(
            Section(Heading(module.DisplayName), Secondary(CapabilityText(module.Capability))),
            Card(Section(Text("Workspace not connected", 18, true),
                Text("This tab is the native workspace entry. Existing production apps are unchanged. Live tool integration is planned for later migration phases."),
                Secondary("Required: " + string.Join(", ", module.Prerequisites.Select(p => p.ToString()))),
                InventoryLabel(module.Id), InventoryScanButton(),
                Action("View tool catalog", () => OpenRoute(WorkspaceRoutes.Tools)),
                Action("Compatibility checks", () => OpenRoute(WorkspaceRoutes.Diagnostics)))),
            Card(Section(Text("Releases and downloads", 18, true), ReleaseLabel(module.Id), ReleaseCheckButton(), ReleaseCheckButton(true),
                StagePackageButton(module.Id), CancelPackageButton(), PackageStatusLabel(),
                Secondary("Downloaded bytes remain inert. No package can run or enter the AutoCAD plugin directory."))),
            Card(Section(Text("Documentation", 18, true),
                new HyperlinkButton { Content = "SurveyX documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") })));
    }

    private UIElement WorkspacePage()
    {
        var rows = new StackPanel { Spacing = 4 };
        foreach (var point in new[]
        {
            ("P001", "400000.000", "3700000.000"),
            ("P002", "400003.000", "3700004.000"),
            ("P003", "400006.000", "3700004.000")
        })
        {
            var line = new Grid { ColumnSpacing = 8 };
            for (int i = 0; i < 3; ++i)
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var values = new[] { point.Item1, point.Item2, point.Item3 };
            for (int i = 0; i < values.Length; i++)
            {
                var label = Text(values[i], 13);
                Grid.SetColumn(label, i);
                line.Children.Add(label);
            }
            rows.Children.Add(Card(line));
        }
        return Page(
            Section(Heading("Workspace"), Secondary("Sample project · read-only synthetic data")),
            Card(Section(Text("Synthetic point set", 18, true),
                Secondary("EPSG:32643 · horizontal metres · test coordinates only"),
                Text("Point / Easting (m) / Northing (m)", 13, true), rows,
                Text("P001 to P002: 3 m east, 4 m north · expected grid distance 5 m"),
                Action("Run background calculation", () => { OpenRoute(WorkspaceRoutes.Jobs); if (_navigation.Active == WorkspaceRoutes.Jobs) _ = RunSampleAsync(); }, true))),
            Card(Section(Text("Project files", 18, true),
                Secondary("File import, editing and durable projects arrive in later phases. The isolated file picker is available now."),
                Action("Test native CSV picker", () => OpenRoute(WorkspaceRoutes.Diagnostics)))));
    }

    private static UIElement HelpPage() => Page(Heading("Help"),
        Card(Section(Text("Documentation", 18, true),
            new HyperlinkButton { Content = "SurveyX Digital documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") })),
        Card(Section(Text("Keyboard shortcuts", 18, true),
            Text("Ctrl+K — search tools and commands"),
            Text("Ctrl+J — background jobs"),
            Text("Ctrl+W — close active tab"),
            Text("Alt+Left / Alt+Right — navigation history"))));
}
