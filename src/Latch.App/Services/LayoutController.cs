using Latch.App.Editor;
using Latch.App.Native;
using Latch.Core.Aspect;
using Latch.Core.Layout;
using Latch.Core.Presets;
using Latch.Core.Recipes;
using Latch.Core.Regions;
using WpfApplication = System.Windows.Application;

namespace Latch.App.Services;

public sealed class LayoutController(
    LayoutSession session,
    MonitorService monitors,
    HighlightService highlight,
    ConfigService config,
    RecipeStore recipes,
    WindowsThemeService theme,
    WorkspaceProfileStore? workspaces = null)
{
    private RegionEditorWindow? _activeEditor;

    public LayoutSession Session => session;

    public WorkspaceProfileStore Workspaces => workspaces ?? new WorkspaceProfileStore();

    public MonitorInfoDto ResolveMonitor(MonitorInfoDto? preferred = null) =>
        preferred ?? monitors.FromCursor() ?? monitors.GetMonitors().First();

    public RegionLayout CycleAndFlash(MonitorInfoDto? targetMonitor = null, int direction = 1)
    {
        var monitor = ResolveMonitor(targetMonitor);
        var layout = session.CyclePresets(monitor.Key, names: null, direction);
        highlight.FlashLayout(monitor, layout);
        Persist();
        return layout;
    }

    public RegionLayout? ApplyPresetIndexAndFlash(int index, MonitorInfoDto? targetMonitor = null)
    {
        var monitor = ResolveMonitor(targetMonitor);
        var layout = session.ApplyPresetByIndex(monitor.Key, index);
        if (layout is null)
        {
            return null;
        }

        highlight.FlashLayout(monitor, layout);
        Persist();
        return layout;
    }

    public RegionLayout ApplyPresetAndFlash(string presetName, MonitorInfoDto? targetMonitor = null)
    {
        var monitor = ResolveMonitor(targetMonitor);
        var layout = session.ApplyPreset(monitor.Key, presetName);
        highlight.FlashLayout(monitor, layout);
        Persist();
        return layout;
    }

    public const string ScratchTemplateToken = "__scratch__";

    public RegionLayout? CreateCustomPreset(
        string name,
        string? templatePresetName,
        MonitorInfoDto? targetMonitor = null,
        bool openEditor = false)
    {
        var monitor = ResolveMonitor(targetMonitor);
        var uniqueName = session.NextUniquePresetName(name);
        var isScratch = string.IsNullOrWhiteSpace(templatePresetName)
                        || string.Equals(templatePresetName, ScratchTemplateToken, StringComparison.OrdinalIgnoreCase);

        RegionLayout created;
        if (isScratch)
        {
            created = RegionLayout.FullMonitor(uniqueName);
        }
        else
        {
            var source = session.FindPreset(templatePresetName)
                         ?? session.GetActive(monitor.Key, monitor.WorkArea)
                         ?? BuiltinPresets.TwoWayHorizontal();

            created = new RegionLayout
            {
                Name = uniqueName,
                Splits = source.Splits,
            };
        }

        if (openEditor)
        {
            return OpenRegionEditor(monitor, created);
        }

        session.AddOrReplacePreset(created);
        session.SetActive(monitor.Key, created);
        highlight.FlashLayout(monitor, created);
        Persist();
        return created;
    }

    public bool RenameCustomPreset(string oldName, string newName)
    {
        if (ConfigService.IsBuiltinName(oldName) || ConfigService.IsBuiltinName(newName))
        {
            return false;
        }

        if (!session.RenamePreset(oldName, newName))
        {
            return false;
        }

        recipes.RenamePresetReferences(oldName, newName.Trim());
        config.RenameDefaultLayoutReference(oldName, newName.Trim());
        Persist();
        return true;
    }

    public RegionLayout ApplyAspectAwareColumns(MonitorInfoDto? targetMonitor = null)
    {
        var monitor = ResolveMonitor(targetMonitor);
        var layout = SplitDistanceSolver.BestEqualColumns(monitor.WorkArea);
        session.SetActive(monitor.Key, layout);
        highlight.FlashLayout(monitor, layout);
        Persist();
        return layout;
    }

    public void HighlightActive(MonitorInfoDto? targetMonitor = null)
    {
        if (targetMonitor is not null)
        {
            highlight.FlashMonitor(targetMonitor.Key);
            return;
        }

        highlight.FlashMonitor();
    }

    public void FlashActiveLayouts()
    {
        foreach (var monitor in monitors.GetMonitors())
        {
            var layout = session.GetActive(monitor.Key, monitor.WorkArea);
            highlight.FlashLayout(monitor, layout);
        }
    }

    public RegionLayout? OpenRegionEditor(MonitorInfoDto? targetMonitor = null, RegionLayout? initialLayout = null)
    {
        if (_activeEditor is { IsLoaded: true })
        {
            _activeEditor.BringEditorToFront(focusCanvas: true);
            return null;
        }

        highlight.ClearPresetPreview(animate: false);

        var monitor = ResolveMonitor(targetMonitor);
        var editor = new RegionEditorWindow(monitor, session, theme, initialLayout);

        if (WpfApplication.Current?.MainWindow is { IsLoaded: true, IsVisible: true } mainWindow)
        {
            editor.Owner = mainWindow;
        }

        _activeEditor = editor;
        try
        {
            editor.ShowDialog();
        }
        finally
        {
            if (ReferenceEquals(_activeEditor, editor))
            {
                _activeEditor = null;
            }
        }

        if (editor.Applied)
        {
            highlight.FlashLayout(monitor, editor.ResultLayout);
            Persist();
            return editor.ResultLayout;
        }

        return null;
    }

    public void CloseEditorForDisplayChange()
    {
        if (_activeEditor is { IsLoaded: true })
        {
            _activeEditor.Close();
        }
    }

    public void RefreshAfterDisplayChange()
    {
        highlight.DismissAllOverlays();
        CloseEditorForDisplayChange();
    }

    public void Persist() =>
        config.SaveFrom(session, recipes, monitors.GetMonitors().Select(m => m.Key), workspaces);
}
