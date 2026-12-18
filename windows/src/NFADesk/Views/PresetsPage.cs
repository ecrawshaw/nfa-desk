using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class PresetsPage : UserControl
{
    private sealed record DeletedPreset(string Deleted, bool Shared);

    public PresetsPage(MainViewModel model, Control? overflow = null)
    {
        CatalogSection<LibraryPresetCatalog>? section = null;
        section = new CatalogSection<LibraryPresetCatalog>(model, "presets", "Loading presets…", false, Render, refresh =>
        {
            var create = ViewParts.Button("New preset", () => _ = EditAsync(null), accent: true);
            create.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.CanUseWorkspace)) { Source = model });
            return Header("Presets", "One pack. A consistent starting point for every item.", ViewParts.Row(refresh, create), overflow);
        });
        Content = new ScrollViewer
        {
            Padding = new Thickness(0, 0, 16, 0),
            Content = new StackPanel { Classes = { "page" }, Children = { section } }
        };

        async Task EditAsync(LibraryPresetCatalog.Preset? preset)
        {
            if (!model.CanUseWorkspace || TopLevel.GetTopLevel(this) is not Window owner) return;
            var sheet = new PresetEditorSheet(model, preset, () => section!.Reload());
            await sheet.CreateWindow(preset is null ? "New preset" : $"Edit {preset.Name}").ShowDialog(owner);
        }

        async Task DeleteAsync(LibraryPresetCatalog.Preset preset)
        {
            if (!model.CanUseWorkspace || TopLevel.GetTopLevel(this) is not Window owner) return;
            var title = preset.Shared ? $"Delete your copy of {preset.Name}?" : $"Delete {preset.Name}?";
            var message = preset.Shared ? $"The shared {preset.Id} preset that comes with NFA Desk takes its place again."
                : "Its file in data/presets/ is removed. Items already in your queue keep their details.";
            if (!await ViewParts.ConfirmAsync(owner, title, message, "Cancel", "Delete")) return;
            try { await model.EngineAsync<DeletedPreset>("preset_delete", new { preset.Id }); }
            catch (Exception ex) { await ViewParts.ConfirmAsync(owner, "Couldn't delete the preset", ex.Message, "OK"); }
            section!.Reload();
        }

        IEnumerable<Control> Render(LibraryPresetCatalog catalog)
        {
            foreach (var problem in catalog.Problems)
                yield return ViewParts.Notice(InfoBarSeverity.Warning, problem);
            if (catalog.Presets.Length == 0) yield return Card(Empty("No presets found in presets/ or data/presets/."));
            foreach (var preset in catalog.Presets)
            {
                var use = ViewParts.Button("Use preset…", () =>
                {
                    if (!model.CanUseWorkspace) return;
                    model.PresetPreselect = preset.Id;
                    model.ShowPresets = true;
                }, accent: catalog.Presets.Length == 1);
                use.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.CanUseWorkspace)) { Source = model });
                var content = new StackPanel { Spacing = 12 };
                var edit = ViewParts.Button("Edit…", () => _ = EditAsync(preset));
                edit.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.CanUseWorkspace)) { Source = model });
                var origin = Secondary(preset.Origin == "shared" ? "Shared" : preset.Shared ? "Yours (replaces shared)" : "Yours", 12);
                origin.VerticalAlignment = VerticalAlignment.Center;
                var actions = ViewParts.Row(origin, edit);
                if (preset.Origin == "yours")
                {
                    var delete = ViewParts.Button(preset.Shared ? "Delete my copy…" : "Delete…", () => _ = DeleteAsync(preset));
                    delete.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.CanUseWorkspace)) { Source = model });
                    actions.Children.Add(delete);
                }
                actions.Children.Add(use);
                content.Children.Add(Across(ViewParts.Text(preset.Name, 19, true), actions));
                foreach (var variant in preset.Variants)
                {
                    content.Children.Add(new Separator());
                    var length = ViewParts.Text($"{variant.OverallLength}″ OAL");
                    length.Width = 110;
                    length.TextAlignment = TextAlignment.Right;
                    content.Children.Add(Across(new StackPanel
                    {
                        Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                        Children = { ViewParts.Text(variant.Label, 14, true), Secondary($"Model: {variant.Model}", 12) }
                    }, ViewParts.Row(ViewParts.Text(string.Join(" / ", variant.Calibers.Select(caliber => caliber.Label))), length)));
                }
                yield return Card(content);
            }
        }
    }
}
