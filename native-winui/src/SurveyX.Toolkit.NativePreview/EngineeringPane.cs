using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;
using Line = Microsoft.UI.Xaml.Shapes.Line;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Engine.Core;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Local-first engineering workbench. All writes require an explicit folder choice and
/// create new snapshots; imported data never changes the selected source. Native preview only.</summary>
internal sealed class EngineeringPane : UserControl, IDisposable
{
    private readonly Window _owner;
    private SurveyProject _project = Sample();
    private SurveyProject? _undo;
    private bool _dirty, _closed, _rendering;
    private CancellationTokenSource? _running;
    private int _page, _selected = -1;
    private int[] _visible = [];
    private string _lastCalculation = "";
    private int _calculationRevision;
    private double _zoom = 1, _panX, _panY;
    private readonly List<Button> _commands = [];
    private readonly TextBlock _summary = ToolPaneUi.Text("");
    private readonly TextBlock _status = ToolPaneUi.Secondary("Ready · local data only");
    private readonly TextBlock _pageStatus = ToolPaneUi.Secondary("");
    private readonly TextBlock _plotStatus = ToolPaneUi.Secondary("");
    private readonly TextBlock _result = ToolPaneUi.Text("Select a method and run a calculation.");
    private readonly TextBox _name = Input("Project name", "Survey project", 100);
    private readonly TextBox _crs = Input("Source EPSG (0 = local grid metres; 4326 = longitude/latitude)", "0", 8);
    private readonly TextBox _vertical = Input("Vertical reference (metres)", "Unknown", 100);
    private readonly TextBox _sheet = Input("Excel worksheet name (only if multiple sheets)", "", 100);
    private readonly TextBox _target = Input("Target EPSG (4326 or WGS84 UTM 326xx/327xx)", "32643", 8);
    private readonly TextBox _filter = Input("Find a point by identifier", "", 64);
    private readonly TextBox _id = Input("Point ID", "", 64);
    private readonly TextBox _x = Input("X / Easting / Longitude", "", 32);
    private readonly TextBox _y = Input("Y / Northing / Latitude", "", 32);
    private readonly TextBox _z = Input("Elevation in metres (optional)", "", 32);
    private readonly TextBox _a = Input("Point A", "P001", 64);
    private readonly TextBox _b = Input("Point B", "P002", 64);
    private readonly TextBox _c = Input("Point C", "P003", 64);
    private readonly TextBox _parameters = new() { Header = "Method inputs", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 100000, MinHeight = 95 };
    private readonly TextBlock _methodHint = ToolPaneUi.Secondary("");
    private readonly ComboBox _method = new() { Header = "Calculation method", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _connect = new() { Content = "DXF: connect consecutive points in file order" };
    private readonly ListView _list = new() { Height = 290, SelectionMode = ListViewSelectionMode.Single };
    private readonly Canvas _plot = new() { Height = 300, MinWidth = 100 };
    private readonly Button _cancel;
    private const int PageSize = 200;

    public bool IsBusy => _running is not null;
    public bool HasUnsavedWork => _dirty;

    public EngineeringPane(Window owner)
    {
        _owner = owner;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_result, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_list, "Point table; select a point to inspect or edit");
        AutomationProperties.SetName(_plot, "Plan view of point positions");
        _cancel = ToolPaneUi.Button("Cancel active task", () => _running?.Cancel());
        _cancel.IsEnabled = false;

        var root = new Grid { Padding = new Thickness(22, 16, 22, 16), RowSpacing = 8 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(ToolPaneUi.Header("Engineering workspace", "Local projects, survey calculations and interoperable deliverables"));
        var header = ToolPaneUi.Stack(_summary, _status, _cancel);
        header.Spacing = 4; Grid.SetRow(header, 1); root.Children.Add(header);
        var pivot = new Pivot();
        pivot.Items.Add(new PivotItem { Header = "Project", Content = Page(
            ToolPaneUi.Card("Local project", ToolPaneUi.Secondary("The initial synthetic sample is not field data. Explicitly import a new point set or reopen a saved project."),
                Command("Load synthetic sample", () => _ = LoadSampleAsync()),
                Command("Open saved .sxproject", () => _ = ImportAsync("project")),
                Command("Save project snapshot", () => _ = ExportAsync(true))),
            ToolPaneUi.Card("Import CSV or Excel", ToolPaneUi.Secondary("Use columns ID,X,Y[,Z], or ID,Easting,Northing[,Elevation] for metre grids. For EPSG:4326 use ID,Longitude,Latitude[,Elevation]. Decimal point; no formula evaluation. Maximum 100,000 points and 32 MiB input."),
                _name, _crs, _vertical, _sheet, Command("Import CSV", () => _ = ImportAsync("csv")),
                Command("Import XLSX", () => _ = ImportAsync("xlsx"))),
            ToolPaneUi.Card("Coordinate conversion", ToolPaneUi.Secondary("Restricted WGS84 UTM zones and EPSG:4326, horizontal only. Local and other datum transformations are not supported. Verify on control points before field use."),
                _target, Command("Convert project coordinates", () => _ = ConvertAsync()))) });
        pivot.Items.Add(new PivotItem { Header = "Points & plan", Content = Page(
            ToolPaneUi.Card("Point table", _filter, _pageStatus,
                ToolPaneUi.Secondary("ID  |  X / Easting  |  Y / Northing  |  Elevation"),
                _list, Row(Command("Previous page", () => { if (_page > 0) { _page--; RefreshList(); } }),
                    Command("Next page", () => { if ((_page + 1) * PageSize < Filtered().Length) { _page++; RefreshList(); } }))),
            ToolPaneUi.Card("Plan view", _plotStatus, _plot,
                Row(Command("Zoom in", () => { _zoom = Math.Min(20, _zoom * 1.35); Draw(); }),
                    Command("Zoom out", () => { _zoom = Math.Max(0.25, _zoom / 1.35); Draw(); }),
                    Command("Fit", () => { _zoom = 1; _panX = _panY = 0; Draw(); })),
                Row(Command("←", () => { _panX -= 30; Draw(); }), Command("→", () => { _panX += 30; Draw(); }),
                    Command("↑", () => { _panY -= 30; Draw(); }), Command("↓", () => { _panY += 30; Draw(); }))),
            ToolPaneUi.Card("Point editor", _id, _x, _y, _z,
                Row(Command("Apply edit", Edit), Command("Add point", Add), Command("Undo last change", Undo)))) });
        pivot.Items.Add(new PivotItem { Header = "Calculations", Content = Page(
            ToolPaneUi.Card("Engineering methods", ToolPaneUi.Secondary("Preview algorithms use explicit grid coordinates and metres; no ground-scale or professional accuracy certification."),
                _method, _methodHint, _a, _b, _c, _parameters, Command("Run calculation", () => _ = CalculateAsync(), true)),
            ToolPaneUi.Card("Result and quality checks", _result)) });
        pivot.Items.Add(new PivotItem { Header = "Export", Content = Page(
            ToolPaneUi.Card("Create deliverable package", ToolPaneUi.Secondary("Pick a local folder. A new uniquely named package is written, with project snapshot, CSV, QA report, and the compatible formats listed below. No existing files are replaced."),
                ToolPaneUi.Text("WGS84/UTM: KML, KMZ and GeoJSON (2D; elevations intentionally omitted). Local/UTM: DXF points; optional consecutive lines (unknown Z becomes 0)."),
                _connect, Command("Export project and compatible files", () => _ = ExportAsync(false), true)),
            ToolPaneUi.Card("Documentation and limits", ToolPaneUi.Secondary("No cloud upload, no CAD automation, no professional approval. Review coordinate and vertical references, input quality and the original data."),
                new HyperlinkButton { Content = "SurveyX documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") })) });
        Grid.SetRow(pivot, 2); root.Children.Add(pivot); Content = root;

        _method.ItemsSource = new[] { "Distance, bearing and slope", "Polygon area — all points in order",
            "Bowditch traverse adjustment", "Level book — rise/fall by BS/FS pairs", "Road tangent station and offset",
            "Parabolic vertical curve", "Triangle terrain interpolation", "Triangle cut/fill to level", "Circular alignment arc" };
        _method.SelectionChanged += (_, _) => MethodChanged(); _method.SelectedIndex = 0;
        _filter.TextChanged += (_, _) => { _page = 0; RefreshList(); };
        _list.SelectionChanged += (_, _) =>
        {
            if (!_rendering && _list.SelectedIndex >= 0 && _list.SelectedIndex < _visible.Length)
                Select(_visible[_list.SelectedIndex]);
        };
        _plot.SizeChanged += (_, _) => Draw();
        RefreshProject();
    }

    private static SurveyProject Sample() => SurveyProject.Create("Synthetic engineering demo", 0, new[]
    {
        new SurveyPoint("P001", 0, 0, 100), new SurveyPoint("P002", 30, 0, 101),
        new SurveyPoint("P003", 30, 40, 103), new SurveyPoint("P004", 0, 40, 99)
    }, "Synthetic");

    private static TextBox Input(string label, string value, int max) => new() { Header = label, Text = value, MaxLength = max };
    private static ScrollViewer Page(params UIElement[] items)
    {
        var panel = ToolPaneUi.Stack(items); panel.Spacing = 12; panel.Padding = new Thickness(0, 10, 8, 20);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    private static ScrollViewer Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var element in items) row.Children.Add(element);
        return new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    private Button Command(string title, Action action, bool primary = false)
    {
        var b = ToolPaneUi.Button(title, () => { if (!IsBusy && !_closed) action(); });
        if (primary) b.Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyPrimaryButtonStyle"];
        _commands.Add(b); return b;
    }

    private static string F(double d) => d.ToString("G17", CultureInfo.InvariantCulture);
    private static string D(double d) => d.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Maybe(double? d) => d.HasValue ? D(d.Value) : "not defined";
    private static int Epsg(TextBox input) => int.TryParse(input.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int code) && SurveyProject.Supported(code)
        ? code : throw new FormatException("Use 0, 4326, 32601–32660 or 32701–32760.");
    private void Status(string value) { if (!_closed) _status.Text = value; }

    private void RefreshProject()
    {
        _summary.Text = $"{_project.Name} · {_project.CrsLabel} · {_project.Points.Length:N0} points · revision {_project.Revision}" + (_dirty ? " · unsaved" : "");
        _page = 0; _selected = -1; _zoom = 1; _panX = _panY = 0;
        _calculationRevision = 0; _lastCalculation = ""; _result.Text = "Select a method and run a calculation.";
        RefreshList(); Draw();
    }
    private void ChangeProject(SurveyProject next, bool dirty, bool keepUndo)
    {
        _undo = keepUndo ? _project : null; _project = next; _dirty = dirty; RefreshProject();
    }
    private int[] Filtered() => Enumerable.Range(0, _project.Points.Length).Where(i => _project.Points[i].Id.Contains(_filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    private void RefreshList()
    {
        var all = Filtered();
        _page = Math.Clamp(_page, 0, Math.Max(0, (all.Length - 1) / PageSize));
        _visible = all.Skip(_page * PageSize).Take(PageSize).ToArray();
        _rendering = true;
        _list.ItemsSource = _visible.Select(i => { var p = _project.Points[i]; return $"{p.Id,-12}  |  {F(p.X)}  |  {F(p.Y)}  |  {(p.Z.HasValue ? F(p.Z.Value) : "—")}"; }).ToArray();
        _list.SelectedIndex = Array.IndexOf(_visible, _selected); _rendering = false;
        _pageStatus.Text = $"{all.Length:N0} matching points · page {_page + 1} of {Math.Max(1, (all.Length + PageSize - 1) / PageSize)}";
    }
    private void Select(int index)
    {
        if (index < 0 || index >= _project.Points.Length) return;
        _selected = index; var p = _project.Points[index];
        _id.Text = p.Id; _x.Text = F(p.X); _y.Text = F(p.Y); _z.Text = p.Z.HasValue ? F(p.Z.Value) : "";
        _rendering = true; _list.SelectedIndex = Array.IndexOf(_visible, index); _rendering = false;
        Draw();
    }
    private SurveyPoint EditedPoint() => new(_id.Text.Trim(), SurveyExchange.Number(_x.Text), SurveyExchange.Number(_y.Text),
        string.IsNullOrWhiteSpace(_z.Text) ? null : SurveyExchange.Number(_z.Text));
    private void Edit()
    {
        if (_selected < 0) { Status("Select a point before editing."); return; }
        try { ChangeProject(_project.Edit(_selected, EditedPoint()), true, true); Status("Edit applied in memory. Save a new snapshot to preserve it."); }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException) { Status("Invalid edit: " + e.Message); }
    }
    private void Add()
    {
        try { var p = (_project with { Revision = checked(_project.Revision + 1), Points = _project.Points.Add(EditedPoint()) }).Validate();
            ChangeProject(p, true, true); Status("Point added in memory."); }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException) { Status("Point not added: " + e.Message); }
    }
    private void Undo()
    {
        if (_undo is null) { Status("No edit to undo."); return; }
        var restored = _undo with { Revision = checked(_project.Revision + 1) };
        ChangeProject(restored, true, false); Status("Prior dataset restored in memory.");
    }

    private void Draw()
    {
        if (_closed || _plot.ActualWidth < 40 || _plot.ActualHeight < 40) return;
        _plot.Children.Clear();
        double w = _plot.ActualWidth, h = _plot.ActualHeight;
        var p = _project.Points;
        double minX = p.Min(x => x.X), maxX = p.Max(x => x.X), minY = p.Min(x => x.Y), maxY = p.Max(x => x.Y);
        double dx = Math.Max(maxX - minX, 1e-12), dy = Math.Max(maxY - minY, 1e-12);
        double scale = Math.Min((w - 40) / dx, (h - 40) / dy) * _zoom;
        var brush = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 48, 128, 188));
        var grid = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(100, 128, 150, 168));
        for (int i = 1; i < 6; i++)
        {
            _plot.Children.Add(new Line { X1 = w*i/6, X2 = w*i/6, Y1 = 0, Y2 = h, Stroke = grid, StrokeThickness = 0.5 });
            _plot.Children.Add(new Line { X1 = 0, X2 = w, Y1 = h*i/6, Y2 = h*i/6, Stroke = grid, StrokeThickness = 0.5 });
        }
        int step = Math.Max(1, (p.Length + 999) / 1000);
        void Dot(int i)
        {
            double px = w/2 + (p[i].X - minX - (maxX-minX)/2) * scale + _panX;
            double py = h/2 - (p[i].Y - minY - (maxY-minY)/2) * scale + _panY;
            if (px < 6 || py < 6 || px > w - 6 || py > h - 6) return;
            double size = i == _selected ? 12 : 6;
            var dot = new Ellipse { Height = size, Width = size, Fill = brush, StrokeThickness = i == _selected ? 2 : 0, Stroke = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 230, 160, 40)) };
            Canvas.SetLeft(dot, px-size/2); Canvas.SetTop(dot, py-size/2); _plot.Children.Add(dot);
            ToolTipService.SetToolTip(dot, p[i].Id); dot.Tapped += (_, _) => { if (!IsBusy) Select(i); };
            if (p.Length <= 30 || i == _selected)
            {
                var label = ToolPaneUi.Secondary(p[i].Id); label.FontSize = 11;
                Canvas.SetLeft(label, Math.Min(px+6, w-64)); Canvas.SetTop(label, Math.Min(py+4, h-18)); _plot.Children.Add(label);
            }
        }
        for (int i = 0; i < p.Length; i += step) if (i != _selected) Dot(i);
        if (_selected >= 0) Dot(_selected);
        _plotStatus.Text = (_project.IsMetric ? $"Grid metres · {F(1/scale)} m/pixel" : "Angular X/Y preview · not a metric map") +
            $" · {(step == 1 ? "All points" : "Sampled display; full dataset retained")} · north/up";
    }

    private async Task<bool> ConfirmReplaceAsync()
    {
        if (IsBusy) { Status("Wait for or cancel the active task."); return false; }
        if (!_dirty) return true;
        var dialog = new ContentDialog { Title = "Unsaved engineering project", Content = "Save a new snapshot first, or explicitly discard the in-memory changes.",
            PrimaryButtonText = "Discard changes", CloseButtonText = "Keep editing", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public Task<bool> ConfirmCloseAsync() => ConfirmReplaceAsync();

    private async Task LoadSampleAsync()
    {
        if (await ConfirmReplaceAsync()) { ChangeProject(Sample(), false, false); Status("Synthetic demonstration loaded."); }
    }

    private async Task RunAsync<T>(string label, Func<CancellationToken, T> worker, Action<T> complete)
    {
        if (IsBusy || _closed || PreviewBootDiagnostics.Enabled) return;
        var source = new CancellationTokenSource(); _running = source;
        foreach (var b in _commands) b.IsEnabled = false; _cancel.IsEnabled = true; Status(label + "…");
        try
        {
            var result = await Task.Run(() => worker(source.Token));
            if (!_closed) complete(result);
        }
        catch (OperationCanceledException) { Status("Cancelled; no new result published."); }
        catch (Exception e) when (e is ArgumentException or FormatException or InvalidDataException or System.Text.Json.JsonException)
        { Status("Task rejected: " + (e is System.Text.Json.JsonException ? "Invalid project document." : e.Message)); }
        catch (Exception) { Status("Task unavailable. Check file access, format and available disk space."); }
        finally
        {
            _running = null; source.Dispose();
            if (!_closed) { foreach (var b in _commands) b.IsEnabled = true; _cancel.IsEnabled = false; }
        }
    }

    private async Task ImportAsync(string kind)
    {
        if (PreviewBootDiagnostics.Enabled || !await ConfirmReplaceAsync()) return;
        try
        {
            string name = _name.Text, vertical = _vertical.Text, sheet = _sheet.Text;
            int epsg = kind == "project" ? 0 : Epsg(_crs);
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(kind == "project" ? ".sxproject" : kind == "xlsx" ? ".xlsx" : ".csv");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_owner));
            var file = await picker.PickSingleFileAsync();
            if (file is null || _closed) return;
            string path = file.Path;
            await RunAsync("Reading and validating source", ct =>
            {
                if (!PreviewUiPreferences.SafePath(path)) throw new ArgumentException("Reparse-point source paths are not accepted.");
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return kind switch
                {
                    "project" => SurveyExchange.ReadProject(stream, ct),
                    "xlsx" => SurveyExchange.ImportExcel(stream, name, epsg, vertical, sheet, ct),
                    _ => SurveyExchange.ImportCsv(stream, name, epsg, vertical, ct)
                };
            }, p => { ChangeProject(p, kind != "project", false); Status("Dataset validated; source remains unchanged."); });
        }
        catch (Exception e) when (e is ArgumentException or FormatException) { Status(e.Message); }
        catch (Exception) { Status("File picker unavailable."); }
    }

    private async Task ConvertAsync()
    {
        try
        {
            int target = Epsg(_target); var snapshot = _project;
            if (target == snapshot.Epsg) { Status("Project already uses this CRS."); return; }
            await RunAsync("Converting coordinates", ct => snapshot.ConvertTo(target, ct),
                p => { ChangeProject(p, true, true); Status("Converted in memory. Heights were not transformed. Verify against control points."); });
        }
        catch (Exception e) when (e is ArgumentException or FormatException) { Status(e.Message); }
    }

    private void MethodChanged()
    {
        _methodHint.Text = _method.SelectedIndex switch
        {
            0 => "Enter two point IDs. Outputs horizontal grid distance, clockwise grid bearing, rise, grade and slope angle.",
            1 => "Use all project points in their imported order. Do not repeat the closing corner. Maximum 2,000 corners; planar area only.",
            2 => "First line: expected total dE,dN (0,0 for a closed traverse). Following lines: observed dE,dN per leg. Bowditch by grid length.",
            3 => "First line: start elevation, optional known end elevation. Following lines: nonnegative backsight,foresight in metres.",
            4 => "Point A and B define a straight tangent; point C is projected to it. Right offset positive; station may lie beyond tangent.",
            5 => "One line: start elevation,length,start grade %,end grade %,station from start. Parabolic curve; engineering standards not checked.",
            6 => "Points A/B/C form one triangle with heights. One line: query x,y inside triangle. No extrapolation.",
            7 => "Points A/B/C form one triangle with heights. One line: constant design elevation. Computes cut and fill over that triangle only.",
            8 => "Point A defines the arc start. One line: initial grid bearing, radius (m), signed deflection degrees (+right), station (m).",
            _ => ""
        };
    }
    private static double[][] Numbers(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split(',').Select(SurveyExchange.Number).ToArray()).ToArray();
    private static void Need(bool ok) { if (!ok) throw new FormatException("Method inputs do not match the required number of values."); }
    private async Task CalculateAsync()
    {
        int mode = _method.SelectedIndex; string a = _a.Text.Trim(), b = _b.Text.Trim(), c = _c.Text.Trim(), parameters = _parameters.Text;
        var snapshot = _project;
        await RunAsync("Calculating", token =>
        {
            SurveyPoint Point(string id) => snapshot.Points.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("A requested point ID does not exist.");
            double[][] n = mode is 2 or 3 or 5 or 6 or 7 or 8 ? Numbers(parameters) : [];
            string result;
            switch (mode)
            {
                case 0:
                    var seg = SurveyCalculations.Segment(Point(a), Point(b), snapshot.Epsg);
                    result = $"Distance {D(seg.DistanceMetres)} m\nGrid bearing {Maybe(seg.GridBearingDegrees)}°\nRise {Maybe(seg.RiseMetres)} m\nGrade {Maybe(seg.GradePercent)}%\nSlope {Maybe(seg.SlopeDegrees)}°"; break;
                case 1:
                    result = $"Planar polygon area {D(SurveyCalculations.PolygonArea(snapshot.Points, snapshot.Epsg, token))} m²"; break;
                case 2:
                    Need(n.Length >= 3 && n.All(v=>v.Length==2)); var tr = SurveyCalculations.Bowditch(n.Skip(1).Select(v=>new TraverseLeg(v[0],v[1])).ToArray(), n[0][0],n[0][1]);
                    result = $"Observed length {D(tr.LengthMetres)} m\nMisclosure {D(tr.MisclosureMetres)} m (E {D(tr.EastMisclosure)}, N {D(tr.NorthMisclosure)})\nAdjusted dE,dN (up to first 100 legs):\n" +
                        string.Join("\n",tr.Adjusted.Take(100).Select(v=>$"{D(v.East)},{D(v.North)}")); break;
                case 3:
                    Need(n.Length >= 2 && n[0].Length is 1 or 2 && n.Skip(1).All(v=>v.Length==2));
                    var lv=SurveyCalculations.Level(n[0][0],n.Skip(1).Select(v=>new LevelObservation(v[0],v[1])).ToArray(), n[0].Length==2?n[0][1]:null);
                    result = $"Final reduced level {D(lv.ReducedLevels[^1])} m\nMisclosure {Maybe(lv.Misclosure)} m\nReduced levels (up to first 100):\n" + string.Join("\n",lv.ReducedLevels.Take(100).Select(D)); break;
                case 4:
                    var station=SurveyCalculations.StationOffset(Point(a),Point(b),Point(c),snapshot.Epsg);
                    result = $"Tangent station {D(station.Station)} m\nRight offset {D(station.RightOffset)} m\nFoot E/X {D(station.Easting)} · N/Y {D(station.Northing)}"; break;
                case 5:
                    Need(n.Length==1 && n[0].Length==5); var curve=SurveyCalculations.VerticalCurve(n[0][0],n[0][1],n[0][2],n[0][3],n[0][4]);
                    result = $"Elevation {D(curve.Elevation)} m\nGrade {D(curve.GradePercent)}%\nTurning station {Maybe(curve.TurningStation)} m"; break;
                case 6:
                    Need(n.Length==1 && n[0].Length==2);
                    result = $"Triangle interpolated elevation {D(SurveyCalculations.TriangleElevation(Point(a),Point(b),Point(c),n[0][0],n[0][1],snapshot.Epsg))} m"; break;
                case 7:
                    Need(n.Length==1 && n[0].Length==1); var earth=SurveyCalculations.TriangleEarthwork(Point(a),Point(b),Point(c),n[0][0],snapshot.Epsg);
                    result = $"Triangle area {D(earth.Area)} m²\nCut {D(earth.Cut)} m³\nFill {D(earth.Fill)} m³\nNet cut {D(earth.NetCut)} m³"; break;
                case 8:
                    Need(n.Length==1 && n[0].Length==4); var arc=SurveyCalculations.CircularArc(Point(a),snapshot.Epsg,n[0][0],n[0][1],n[0][2],n[0][3]);
                    result = $"Arc length {D(arc.Length)} m\nX {D(arc.X)} · Y {D(arc.Y)}\nTangent bearing {D(arc.TangentBearing)}°"; break;
                default: throw new ArgumentException("Select a calculation method.");
            }
            token.ThrowIfCancellationRequested();
            return $"Method: {mode switch { 0 => "Segment", 1 => "Polygon area", 2 => "Bowditch", 3 => "Level book", 4 => "Tangent station", 5 => "Vertical curve", 6 => "Triangle interpolation", 7 => "Triangle cut/fill", 8 => "Circular arc", _ => "Unknown" }}\n" +
                $"Points: {a}, {b}, {c}\n" + (n.Length > 0 ? "Inputs:\n" + parameters + "\n" : "") + result;
        }, result => { _lastCalculation = result; _calculationRevision = snapshot.Revision; _result.Text = result + "\n\nPreview only; verify input CRS, assumptions and independent references."; Status("Calculation complete."); });
    }

    private async Task ExportAsync(bool snapshotOnly)
    {
        if (PreviewBootDiagnostics.Enabled || IsBusy) return;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary }; picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_owner));
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null || _closed) return;
            var p = _project; bool connect = _connect.IsChecked == true;
            string result = _calculationRevision == p.Revision ? _lastCalculation : "";
            string path = folder.Path;
            await RunAsync("Writing a new local package", token => ExportPackage(path, p, connect, snapshotOnly, result, token),
                saved => { _dirty = false; _summary.Text = $"{p.Name} · {p.CrsLabel} · {p.Points.Length:N0} points · revision {p.Revision} · saved"; Status("Created " + Path.GetFileName(saved) + " in the selected folder."); });
        }
        catch (Exception) { Status("Folder picker unavailable."); }
    }

    private static string ExportPackage(string folder, SurveyProject p, bool connect, bool snapshotOnly, string result, CancellationToken token)
    {
        if (!PreviewUiPreferences.SafePath(folder) || !Directory.Exists(folder)) throw new ArgumentException("Choose an existing ordinary local folder.");
        string suffix = Guid.NewGuid().ToString("N"), stage = Path.Combine(folder, ".surveyx-" + suffix + ".stage");
        string final = Path.Combine(folder, "SurveyX-" + suffix[..12]);
        if (Directory.Exists(stage) || File.Exists(stage) || Directory.Exists(final) || File.Exists(final)) throw new IOException("Destination conflict.");
        Directory.CreateDirectory(stage);
        var written = new List<string>();
        bool committed = false;
        try
        {
            void Write(string name, Action<Stream> action)
            {
                token.ThrowIfCancellationRequested();
                string path = Path.Combine(stage, name);
                if (!PreviewUiPreferences.SafePath(path)) throw new IOException("Unsafe destination.");
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                written.Add(path); action(stream); stream.Flush(true);
            }
            Write("project.sxproject", s=>SurveyExchange.WriteProject(s,p));
            string Hash(string path)
            {
                using var stream = File.OpenRead(path);
                return System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            }
            string snapshotHash = Hash(Path.Combine(stage, "project.sxproject"));
            Write("qa.txt", s=>{ using var w=new StreamWriter(s,new UTF8Encoding(false),1024,true);w.Write(SurveyExchange.Report(p)); w.WriteLine("Snapshot SHA-256: " + snapshotHash); if(result.Length>0) w.WriteLine("\nLatest calculation (preview):\n"+result); });
            if (!snapshotOnly)
            {
                Write("points.csv", s=>SurveyExchange.WriteCsv(s,p,token));
                if (p.Epsg != 0)
                {
                    Write("points.kml", s=>SurveyExchange.WriteKml(s,p,token)); Write("points.kmz", s=>SurveyExchange.WriteKmz(s,p,token));
                    Write("points.geojson", s=>SurveyExchange.WriteGeoJson(s,p,token));
                }
                if (p.IsMetric) Write("survey.dxf", s=>SurveyExchange.WriteDxf(s,p,connect,token));
            }
            var manifest = written.Select(path => Hash(path) + "  " + Path.GetFileName(path)).ToArray();
            Write("SHA256SUMS.txt", s=>{ using var w=new StreamWriter(s,new UTF8Encoding(false),1024,true); foreach(var line in manifest) w.WriteLine(line); });
            token.ThrowIfCancellationRequested(); Directory.Move(stage, final); committed=true; return final;
        }
        finally
        {
            if (!committed)
            {
                // Only files created under this operation's unique directory; no recursive delete.
                foreach (var path in written) try { if (PreviewUiPreferences.SafePath(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { if (PreviewUiPreferences.SafePath(stage)) Directory.Delete(stage, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose() { _closed = true; _running?.Cancel(); }
}
