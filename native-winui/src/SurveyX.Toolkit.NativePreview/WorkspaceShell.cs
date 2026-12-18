using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Typed construction avoids XAML string-to-control conversion during app startup.
/// Page content, styles and native controls remain the same platform-native workspace.</summary>
public sealed partial class MainWindow
{
    private StackPanel BrandText = null!;
    private AutoSuggestBox GlobalSearch = null!;
    private NavigationView Navigation = null!;
    private Button BackButton = null!;
    private Button ForwardButton = null!;
    private TextBlock Breadcrumb = null!;
    private TabView WorkspaceTabs = null!;
    private TextBlock StatusText = null!;

    private void InitializeShell()
    {
        ShellRoot.Style = ResourceStyle("SurveyShellStyle");
        ShellRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ShellRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        ShellRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        PreviewBootDiagnostics.Mark("Shell:header");
        var header = new Grid { ColumnSpacing = 20 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, VerticalAlignment = VerticalAlignment.Center };
        var markText = Text("SX", 14, true);
        markText.Style = ResourceStyle("SurveyHeroTextStyle");
        markText.HorizontalAlignment = HorizontalAlignment.Center;
        markText.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(new Border
        {
            Width = 36, Height = 36, Child = markText, Style = ResourceStyle("SurveyBrandMarkStyle")
        });
        BrandText = Section(Text("SurveyX Toolkit", 16, true), Secondary("SurveyX Digital"));
        BrandText.Spacing = 0;
        BrandText.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(BrandText);
        header.Children.Add(brand);

        GlobalSearch = new AutoSuggestBox
        {
            PlaceholderText = "Search tools and commands  ·  Ctrl+K",
            QueryIcon = new SymbolIcon(Symbol.Find),
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(GlobalSearch, "Search tools and commands");
        GlobalSearch.TextChanged += GlobalSearch_TextChanged;
        GlobalSearch.QuerySubmitted += GlobalSearch_QuerySubmitted;
        Grid.SetColumn(GlobalSearch, 1);
        header.Children.Add(GlobalSearch);
        var jobs = IconButton(Symbol.Clock, "Open background jobs (Ctrl+J)", OpenJobs_Click);
        Grid.SetColumn(jobs, 2);
        header.Children.Add(jobs);
        ShellRoot.Children.Add(new Border
        {
            Style = ResourceStyle("SurveyShellDividerStyle"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 8, 16, 8), Child = header
        });

        PreviewBootDiagnostics.Mark("Shell:navigation");
        Navigation = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            OpenPaneLength = 194,
            CompactPaneLength = 48,
            IsSettingsVisible = false,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = true,
            AlwaysShowHeader = false
        };
        Navigation.MenuItems.Add(NavItem("Overview", "home", Symbol.Home));
        Navigation.MenuItems.Add(NavItem("Workspace", "workspace", Symbol.Folder));
        Navigation.MenuItems.Add(NavItem("Engineering", "engineering", Symbol.Calculator));
        Navigation.MenuItems.Add(NavItem("Tools", "tools", Symbol.AllApps));
        Navigation.MenuItems.Add(NavItem("Activity", "jobs", Symbol.Clock));
        Navigation.FooterMenuItems.Add(NavItem("Account", "account", Symbol.Contact));
        Navigation.FooterMenuItems.Add(NavItem("Settings", "settings", Symbol.Setting));
        Navigation.FooterMenuItems.Add(NavItem("Help", "help", Symbol.Help));
        Navigation.FooterMenuItems.Add(NavItem("Diagnostics", "diagnostics", Symbol.Repair));
        Navigation.ItemInvoked += Navigation_ItemInvoked;

        PreviewBootDiagnostics.Mark("Shell:tabs");
        var content = new Grid { Style = ResourceStyle("SurveyContentStyle") };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var toolbar = new Grid { Padding = new Thickness(10, 5, 10, 5), ColumnSpacing = 6 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        BackButton = IconButton(Symbol.Back, "Back (Alt+Left)", Back_Click);
        ForwardButton = IconButton(Symbol.Forward, "Forward (Alt+Right)", Forward_Click);
        Grid.SetColumn(ForwardButton, 1);
        Breadcrumb = Text("", 14, true);
        Breadcrumb.VerticalAlignment = VerticalAlignment.Center;
        Breadcrumb.TextTrimming = TextTrimming.CharacterEllipsis;
        Breadcrumb.TextWrapping = TextWrapping.NoWrap;
        Grid.SetColumn(Breadcrumb, 2);
        toolbar.Children.Add(BackButton);
        toolbar.Children.Add(ForwardButton);
        toolbar.Children.Add(Breadcrumb);
        content.Children.Add(new Border { Style = ResourceStyle("SurveyShellDividerStyle"), BorderThickness = new Thickness(1, 0, 0, 1), Child = toolbar });
        WorkspaceTabs = new TabView
        {
            IsAddTabButtonVisible = false,
            CanReorderTabs = false,
            TabWidthMode = TabViewWidthMode.SizeToContent
        };
        WorkspaceTabs.SelectionChanged += Tabs_SelectionChanged;
        WorkspaceTabs.TabCloseRequested += Tabs_TabCloseRequested;
        Grid.SetRow(WorkspaceTabs, 1);
        content.Children.Add(WorkspaceTabs);
        Navigation.Content = content;
        Grid.SetRow(Navigation, 1);
        ShellRoot.Children.Add(Navigation);

        PreviewBootDiagnostics.Mark("Shell:status");
        var footer = new Grid { ColumnSpacing = 16 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StatusText = Text("Native preview • account connection is opt-in", 12);
        StatusText.TextTrimming = TextTrimming.CharacterEllipsis;
        StatusText.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetLiveSetting(StatusText, AutomationLiveSetting.Polite);
        footer.Children.Add(StatusText);
        var version = Secondary(PreviewBuild.Version + " · WinUI 3");
        version.FontSize = 12;
        Grid.SetColumn(version, 1);
        footer.Children.Add(version);
        var bottom = new Border
        {
            Style = ResourceStyle("SurveyShellDividerStyle"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 7, 16, 7), Child = footer
        };
        Grid.SetRow(bottom, 2);
        ShellRoot.Children.Add(bottom);

        PreviewBootDiagnostics.Mark("Shell:accelerators");
        AddShortcut(VirtualKey.K, VirtualKeyModifiers.Control, SearchShortcut_Invoked);
        AddShortcut(VirtualKey.W, VirtualKeyModifiers.Control, CloseTabShortcut_Invoked);
        AddShortcut(VirtualKey.J, VirtualKeyModifiers.Control, JobsShortcut_Invoked);
        AddShortcut(VirtualKey.Left, VirtualKeyModifiers.Menu, BackShortcut_Invoked);
        AddShortcut(VirtualKey.Right, VirtualKeyModifiers.Menu, ForwardShortcut_Invoked);
    }

    private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers,
        TypedEventHandler<KeyboardAccelerator, KeyboardAcceleratorInvokedEventArgs> action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += action;
        ShellRoot.KeyboardAccelerators.Add(accelerator);
    }

    private static NavigationViewItem NavItem(string label, string route, Symbol symbol) =>
        new() { Content = label, Tag = route, Icon = new SymbolIcon(symbol) };

    private static Button IconButton(Symbol icon, string description, RoutedEventHandler action)
    {
        var result = new Button { Content = new SymbolIcon(icon), Style = ResourceStyle("SurveyButtonStyle"), Width = 36, Padding = new Thickness(6), MinHeight = 32 };
        AutomationProperties.SetName(result, description);
        ToolTipService.SetToolTip(result, description);
        result.Click += action;
        return result;
    }
}
