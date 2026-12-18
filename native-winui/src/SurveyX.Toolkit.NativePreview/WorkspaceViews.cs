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
        button.Style = ResourceStyle(primary ? "SurveyPrimaryButtonStyle" : "SurveyButtonStyle");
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
            Spacing = 14, MaxWidth = 1440, Padding = new Thickness(22, 16, 22, 24)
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
        WorkspaceRoutes.Engineering => new EngineeringPane(this),
        WorkspaceRoutes.Tools => ToolsPage(),
        WorkspaceRoutes.Jobs => JobsPage(),
        WorkspaceRoutes.Account => new AccountPane(_accountHost),
        WorkspaceRoutes.Settings => SettingsPage(),
        WorkspaceRoutes.Help => HelpPage(),
        WorkspaceRoutes.Diagnostics => new DiagnosticsPane(this),
        _ => ToolPage(route)
    };

    // Shared components use theme resources, so changing the Windows theme updates open tabs.
    private static TextBlock SectionTitle(string content) =>
        new() { Text = content, Style = ResourceStyle("SurveySectionTitleStyle") };

    private static StackPanel PageHeader(string title, string subtitle)
    {
        var panel = Section(Heading(title), Secondary(subtitle));
        panel.Spacing = 3;
        return panel;
    }

    private static Border IconTile(Symbol symbol, double size = 32) => new()
    {
        Width = size, Height = size,
        HorizontalAlignment = HorizontalAlignment.Left,
        Style = ResourceStyle("SurveyIconTileStyle"),
        Child = new SymbolIcon(symbol) { Style = ResourceStyle("SurveyIconStyle"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };

    private static Grid ResponsiveCards(IReadOnlyList<FrameworkElement> cards, int maxColumns = 3, double minimum = 225)
    {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        foreach (var card in cards) grid.Children.Add(card);
        int current = 0;
        void Layout(double width)
        {
            int columns = Math.Clamp((int)((width + 10) / (minimum + 10)), 1, maxColumns);
            if (columns == current) return;
            current = columns;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < (cards.Count + columns - 1) / columns; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < cards.Count; i++)
            {
                Grid.SetColumn(cards[i], i % columns);
                Grid.SetRow(cards[i], i / columns);
            }
        }
        Layout(0);
        grid.SizeChanged += (_, args) => Layout(args.NewSize.Width);
        return grid;
    }

    private UIElement HomePage()
    {
        var startTitle = Text("Your survey workspace", 22, true);
        startTitle.Style = ResourceStyle("SurveyHeroTextStyle");
        var startDescription = new TextBlock
        {
            Text = "Import points, calculate geometry and export deliverables locally.",
            Style = ResourceStyle("SurveyHeroDescriptionStyle")
        };
        var start = Action("Open engineering workspace", () => OpenRoute(WorkspaceRoutes.Engineering), true);
        var heroContent = Section(startTitle, startDescription, start);
        heroContent.Spacing = 6;
        var hero = new Border { Style = ResourceStyle("SurveyHeroStyle"), Padding = new Thickness(16, 13, 16, 13), Child = heroContent };

        _catalogStatus = Secondary("Checking tool catalog…");
        AutomationProperties.SetLiveSetting(_catalogStatus, AutomationLiveSetting.Polite);
        var toolsHeading = Section(SectionTitle("Surveying tools"), _catalogStatus);
        toolsHeading.Spacing = 2;
        var headingRow = new Grid { ColumnSpacing = 10 };
        headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headingRow.Children.Add(toolsHeading);
        var manage = Action("Manage tools", () => OpenRoute(WorkspaceRoutes.Tools));
        manage.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(manage, 1); headingRow.Children.Add(manage);

        var resume = Card(Section(SectionTitle("Continue working"),
            Secondary("Resume the last web workspace. Unsaved changes are not restored."),
            Action("Reopen last web tool", () =>
            {
                if (_webSession.LastTool is { } id) OpenRoute("tools/" + id);
                else StatusText.Text = "No web workspace has been opened yet.";
            })));
        var calculation = Card(Section(SectionTitle("Calculation engine"),
            Secondary("Run a synthetic 100,000-segment job using the native C# engine."),
            Action("Run calculation demo", () => { OpenRoute(WorkspaceRoutes.Jobs); if (_navigation.Active == WorkspaceRoutes.Jobs) _ = RunSampleAsync(); })));
        return Page(PageHeader("Overview", "Surveying and civil engineering"),
            hero, headingRow, ToolCards(compact: true), ResponsiveCards([resume, calculation], 2, 280));
    }

    private UIElement ToolsPage() => Page(
        PageHeader("Tool library", "Open surveying tools, inspect installations and manage staged downloads."),
        Card(Section(SectionTitle("Installation and releases"),
            Secondary("Check local installations and release information. Downloads are staged without installation."),
            ResponsiveCards([InventoryScanButton(), ReleaseCheckButton(), ReleaseCheckButton(true),
                Action("Refresh catalog", () => _ = RefreshCatalogAsync())], 2, 230),
            PackageStatusLabel())),
        ToolCards());

    private static (Symbol Icon, string Description) ToolVisual(string id) => id switch
    {
        "excel-to-kml" => (Symbol.World, "Survey spreadsheets to KML"),
        "traverse" => (Symbol.Calculator, "Traverse and level calculations"),
        "slope" => (Symbol.Directions, "Grade, slope and angle calculations"),
        "auto-draft" => (Symbol.Edit, "Survey drafting workflows"),
        "folder-manager" => (Symbol.Folder, "Organize survey project folders"),
        "roadpro" => (Symbol.Repair, "Road design in AutoCAD"),
        _ => (Symbol.AllApps, "Surveying workspace")
    };

    private UIElement ToolCards(bool compact = false)
    {
        var cards = ModuleCatalog.BuiltIn.Select(module =>
        {
            var visual = ToolVisual(module.Id);
            var top = new Grid { ColumnSpacing = 10 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.Children.Add(IconTile(visual.Icon, 30));
            var kind = Secondary(CapabilityText(module.Capability));
            kind.FontSize = 12;
            kind.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(kind, 1); top.Children.Add(kind);
            var body = new StackPanel { Spacing = 5 };
            body.Children.Add(top);
            body.Children.Add(Text(module.DisplayName, 16, true));
            body.Children.Add(Secondary(visual.Description));
            if (compact)
            {
                var tile = new Button { Style = ResourceStyle("SurveyToolTileStyle"), Content = body };
                AutomationProperties.SetName(tile, module.DisplayName + " — " + visual.Description);
                ToolTipService.SetToolTip(tile, "Open " + module.DisplayName);
                tile.Click += (_, _) => OpenRoute(module.EntryRoute);
                return (FrameworkElement)tile;
            }
            body.Children.Add(InventoryLabel(module.Id));
            body.Children.Add(ReleaseLabel(module.Id));
            var open = Action("Open workspace", () => OpenRoute(module.EntryRoute));
            open.Margin = new Thickness(0, 3, 0, 0);
            body.Children.Add(open);
            var card = Card(body);
            card.Padding = new Thickness(12);
            return (FrameworkElement)card;
        }).ToArray();
        return ResponsiveCards(cards, 3, 215);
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
        var packages = Section(InventoryLabel(module.Id), InventoryScanButton(), ReleaseLabel(module.Id),
            ReleaseCheckButton(), ReleaseCheckButton(true), StagePackageButton(module.Id), CancelPackageButton(), PackageStatusLabel(),
            Secondary("Downloads are staged only; installation is disabled."));
        return module.Id == "roadpro"
            ? new RoadProPane(this, _accountHost, packages)
            : new CompanionToolPane(this, _accountHost, module.Id, module.DisplayName, packages);
    }

    private UIElement WorkspacePage()
    {
        var rows = new StackPanel { Spacing = 0 };
        UIElement Row(string id, string east, string north, bool header = false)
        {
            var line = new Grid { Padding = new Thickness(10, 10, 10, 10), ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.65, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var values = new[] { id, east, north };
            for (int i = 0; i < values.Length; i++)
            {
                var label = header ? Secondary(values[i]) : Text(values[i], 13, i == 0);
                if (i > 0) label.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(label, i);
                line.Children.Add(label);
            }
            return new Border { Style = ResourceStyle("SurveyRuleStyle"),
                BorderThickness = new Thickness(0, 0, 0, 1), Child = line };
        }
        rows.Children.Add(Row("Point", "Easting (m)", "Northing (m)", true));
        rows.Children.Add(Row("P001", "400000.000", "3700000.000"));
        rows.Children.Add(Row("P002", "400003.000", "3700004.000"));
        rows.Children.Add(Row("P003", "400006.000", "3700004.000"));

        var points = Card(Section(SectionTitle("Point table"),
            Secondary("3 synthetic points · EPSG:32643"), rows,
            Secondary("P001 → P002: 3 m east, 4 m north; grid distance 5 m.")));
        var plot = Card(Section(SectionTitle("Plan view"),
            Secondary("Sample coordinates · local offsets (m)"), SamplePlot()));
        var project = Card(Section(SectionTitle("Project files"),
            Secondary("Open the engineering workbench for local project import, point editing and exports."),
            Action("Open engineering workspace", () => OpenRoute(WorkspaceRoutes.Engineering))));
        var calculation = Card(Section(SectionTitle("Calculate distances"),
            Secondary("Process a synthetic dataset in the background."),
            Action("Run background calculation", () => { OpenRoute(WorkspaceRoutes.Jobs); if (_navigation.Active == WorkspaceRoutes.Jobs) _ = RunSampleAsync(); }, true)));
        return Page(PageHeader("Workspace", "Sample project · read-only synthetic data"),
            ResponsiveCards([points, plot], 2, 320), ResponsiveCards([calculation, project], 2, 280));
    }

    private static UIElement SamplePlot()
    {
        // Equal scale: 27 pixels per metre. Coordinates are the sample offsets, not a fabricated basemap.
        var canvas = new Canvas { Width = 244, Height = 160 };
        var stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 76, 151, 206));
        var gridStroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(150, 143, 158, 173));
        void Line(double x1, double y1, double x2, double y2, Microsoft.UI.Xaml.Media.Brush brush, double thickness)
        {
            canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Line
            { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = thickness });
        }
        void Label(string value, double x, double y)
        {
            var label = Secondary(value);
            label.FontSize = 10;
            Canvas.SetLeft(label, x); Canvas.SetTop(label, y); canvas.Children.Add(label);
        }
        for (int x = 0; x <= 6; x++) Line(34 + 27 * x, 18, 34 + 27 * x, 126, gridStroke, 0.6);
        for (int y = 0; y <= 4; y++) Line(34, 126 - 27 * y, 196, 126 - 27 * y, gridStroke, 0.6);
        Line(34, 126, 115, 18, stroke, 2.5);
        Line(115, 18, 196, 18, stroke, 2.5);
        foreach (var point in new[] { (34d, 126d, "P001"), (115d, 18d, "P002"), (196d, 18d, "P003") })
        {
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, Fill = stroke };
            Canvas.SetLeft(dot, point.Item1 - 4); Canvas.SetTop(dot, point.Item2 - 4); canvas.Children.Add(dot);
            Label(point.Item3, point.Item1 + 6, point.Item2 + 4);
        }
        Label("N (m)", 2, 0); Label("4", 18, 13); Label("0", 18, 122);
        Label("0", 32, 143); Label("3", 113, 143); Label("6", 194, 143); Label("E (m)", 210, 143);
        return new Viewbox { Child = canvas, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, MaxHeight = 190 };
    }

    private static UIElement HelpPage() => Page(PageHeader("Help & documentation", "Find product guides and keyboard shortcuts."),
        Card(Section(Text("Documentation", 18, true),
            new HyperlinkButton { Content = "SurveyX Digital documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") })),
        Card(Section(Text("Keyboard shortcuts", 18, true),
            Text("Ctrl+K — search tools and commands"),
            Text("Ctrl+J — background jobs"),
            Text("Ctrl+W — close active tab"),
            Text("Alt+Left / Alt+Right — navigation history"))));
}
