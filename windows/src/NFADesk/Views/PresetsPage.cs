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
    public PresetsPage(MainViewModel model, Control? overflow = null)
    {
        Content = new ScrollViewer
        {
            Padding = new Thickness(0, 0, 16, 0),
            Content = new StackPanel
            {
                Classes = { "page" },
                Children = { new CatalogSection<LibraryPresetCatalog>(model, "presets", "Loading presets…", false,
                    Render, refresh => Header("Presets", "One pack. A consistent starting point for every item.", refresh, overflow)) }
            }
        };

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
                content.Children.Add(Across(ViewParts.Text(preset.Name, 19, true),
                    ViewParts.Row(Secondary(preset.Origin == "shared" ? "Shared" : "Yours", 12), use)));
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
