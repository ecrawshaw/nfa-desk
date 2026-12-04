using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed partial class WelcomeView : UserControl
{
    public WelcomeView() => AvaloniaXamlLoader.Load(this);

    public WelcomeView(MainViewModel model) : this()
    {
        DataContext = model;
        this.FindControl<Button>("Choose")!.Command = model.ChooseWorkspaceCommand;
        this.FindControl<Button>("Install")!.Command = model.InstallForSetupCommand;
        void Update()
        {
            var installer = model.SetupInstaller;
            var hasFolder = model.Workspace is not null;
            this.FindControl<TextBlock>("Heading")!.Text = hasFolder ? "Set up your workspace" : "Your forms. One workspace.";
            this.FindControl<TextBlock>("Description")!.Text = hasFolder
                ? "Install the helper's private Python environment and browser. The installer runs here and shows its progress."
                : "Connect your existing eforms-form1 folder to see your inventory and run the helper.";
            this.FindControl<Button>("Install")!.IsVisible = hasFolder && !model.Running;
            this.FindControl<Button>("Choose")!.IsVisible = model.ManagedFolder is null && !model.Running;
            this.FindControl<TextBlock>("Phase")!.Text = installer.Phase.Title();
            this.FindControl<TextBlock>("Phase")!.IsVisible = hasFolder && installer.Running;
            var log = this.FindControl<TextBox>("Log")!;
            log.Text = installer.Log;
            log.IsVisible = hasFolder && installer.Log.Length > 0;
            if (log.IsVisible) log.CaretIndex = installer.Log.Length;
        }
        model.PropertyChanged += (_, _) => Update();
        model.SetupInstaller.PropertyChanged += (_, _) => Update();
        Update();
    }
}
