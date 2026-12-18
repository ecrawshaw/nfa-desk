using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using Avalonia.VisualTree;
using NFADesk.ViewModels;

namespace NFADesk.Views;

/// <summary>Loads only while attached and ignores responses from superseded requests.</summary>
internal sealed class CatalogSection<T> : UserControl where T : class
{
    private readonly MainViewModel model;
    private readonly Button refresh;
    private readonly StackPanel body = new() { Spacing = 12 };
    private readonly StackPanel results = new() { Spacing = 12 };
    private readonly string method;
    private readonly string loadingText;
    private readonly bool reloadAfterRun;
    private readonly Func<T, IEnumerable<Control>> render;
    private int generation;
    private bool loading;

    public CatalogSection(MainViewModel model, string method, string loadingText, bool reloadAfterRun,
        Func<T, IEnumerable<Control>> render, Func<Button, Control> header)
    {
        this.model = model;
        this.method = method;
        this.loadingText = loadingText;
        this.reloadAfterRun = reloadAfterRun;
        this.render = render;
        refresh = ViewParts.Button("Refresh", () => _ = LoadAsync());
        body.Children.AddRange([header(refresh), results]);
        Content = body;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        model.PropertyChanged += ModelChanged;
        _ = LoadAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        model.PropertyChanged -= ModelChanged;
        generation++;
        base.OnDetachedFromVisualTree(e);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Workspace) ||
            reloadAfterRun && (e.PropertyName == nameof(MainViewModel.Running) && !model.Running ||
                e.PropertyName == nameof(MainViewModel.ActiveRun) && model.ActiveRun is null))
            _ = LoadAsync();
        else if (e.PropertyName is nameof(MainViewModel.Running) or nameof(MainViewModel.ActiveRun))
            UpdateRefresh();
    }

    private void UpdateRefresh() => refresh.IsEnabled = !loading && model.CanSetUp;

    public void Reload() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        var request = ++generation;
        loading = true;
        UpdateRefresh();
        results.Children.Clear();
        results.Children.Add(ViewParts.Row(
            new ProgressBar { IsIndeterminate = true, Width = 48, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
            LibraryParts.Secondary(loadingText)));
        try
        {
            var catalog = await model.EngineAsync<T>(method);
            if (request != generation) return;
            results.Children.Clear();
            results.Children.AddRange(render(catalog));
        }
        catch (Exception ex)
        {
            if (request != generation) return;
            results.Children.Clear();
            results.Children.Add(ViewParts.Notice(InfoBarSeverity.Error, ex.Message));
        }
        finally
        {
            if (request == generation)
            {
                loading = false;
                UpdateRefresh();
            }
        }
    }
}
