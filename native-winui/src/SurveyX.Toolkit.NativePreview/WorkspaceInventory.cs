using Microsoft.UI.Xaml.Controls;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, ToolInstallation> _inventory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WeakReference<TextBlock>>> _inventoryLabels = new(StringComparer.Ordinal);
    private readonly List<WeakReference<Button>> _scanButtons = [];
    private bool _inventoryScanning;
    private string? _inventoryError;

    private TextBlock InventoryLabel(string toolId)
    {
        var label = Secondary(InventoryMessage(toolId));
        if (!_inventoryLabels.TryGetValue(toolId, out var labels))
            _inventoryLabels.Add(toolId, labels = []);
        labels.RemoveAll(x => !x.TryGetTarget(out _));
        labels.Add(new(label));
        return label;
    }

    private Button InventoryScanButton()
    {
        var button = Action("Scan installed tools", () => _ = ScanInventoryAsync());
        button.IsEnabled = !_inventoryScanning;
        _scanButtons.RemoveAll(x => !x.TryGetTarget(out _));
        _scanButtons.Add(new(button));
        return button;
    }

    private string InventoryMessage(string id)
    {
        if (_inventoryScanning) return "Checking local installation…";
        if (_inventoryError is not null) return _inventoryError;
        if (!_inventory.TryGetValue(id, out var item)) return "Local installation not checked.";
        string version = item.ExecutableVersion ?? item.RegisteredVersion ?? "unknown version";
        string message = item.State switch
        {
            ToolInstallState.Detected => "Detected · " + version,
            ToolInstallState.RegisteredOnly => "Registered · executable not verified · " + version,
            ToolInstallState.LegacyCopy => "Legacy folder copy · " + version,
            ToolInstallState.Conflicting => "Conflicting installations or versions · review manually",
            ToolInstallState.NotFound => "No known installation found",
            _ => "Installation could not be verified"
        };
        if (item.VersionMismatch)
            message += $" · registered {item.RegisteredVersion}, file {item.ExecutableVersion}";
        if (item.ScanIncomplete) message += " · incomplete evidence";
        if (id == "roadpro") message += item.AutoCad switch
        {
            AutoCadEvidence.RegistryPresent => " · AutoCAD registry evidence (edition/compatibility unverified)",
            AutoCadEvidence.NotFound => " · AutoCAD registry evidence not found",
            _ => " · AutoCAD prerequisite unknown"
        };
        return message;
    }

    private void RefreshInventoryLabels()
    {
        foreach (var (id, labels) in _inventoryLabels)
        {
            labels.RemoveAll(x => !x.TryGetTarget(out _));
            foreach (var reference in labels)
                if (reference.TryGetTarget(out var label)) label.Text = InventoryMessage(id);
        }
        _scanButtons.RemoveAll(x => !x.TryGetTarget(out _));
        foreach (var reference in _scanButtons)
            if (reference.TryGetTarget(out var button)) button.IsEnabled = !_inventoryScanning;
    }

    private async Task ScanInventoryAsync()
    {
        if (_closed || _inventoryScanning) return;
        _inventoryScanning = true;
        _inventoryError = null;
        RefreshInventoryLabels();
        try
        {
            var detector = new ReadOnlyToolInventory(new WindowsToolInventory());
            var result = await Task.Run(() => detector.Scan(_lifetime.Token), _lifetime.Token);
            if (_closed) return;
            _inventory.Clear();
            foreach (var item in result) _inventory[item.ToolId] = item;
        }
        catch (OperationCanceledException) { }
        catch (Exception) { _inventoryError = "Local scan unavailable."; }
        finally
        {
            _inventoryScanning = false;
            if (!_closed) { RefreshInventoryLabels(); RefreshPackageLabels(); }
        }
    }
}
