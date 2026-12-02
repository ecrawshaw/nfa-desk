namespace NFADesk.Views;

public sealed partial class MainWindow
{
    private void ShowFilingSheet(string title, FilingSheet content, Action dismissed)
    {
        var window = content.CreateWindow(title);
        sheet = window;
        window.Closed += (_, _) => { sheet = null; dismissed(); };
        _ = window.ShowDialog(this);
    }
}
