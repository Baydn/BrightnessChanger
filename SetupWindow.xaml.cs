using System.Windows;

namespace BrightnessChanger;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.Apply(this);

        VersionText.Text = $"Version {Installer.Version}";
        if (Installer.IsInstalled)
        {
            InstallButton.Content = "Update";
            DesktopCheck.IsChecked = Installer.HasDesktopShortcut;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        bool desktop = DesktopCheck.IsChecked == true;
        InstallButton.IsEnabled = false;
        DesktopCheck.IsEnabled = false;
        InstallButton.Content = "Installing…";
        try
        {
            await Task.Run(() => Installer.Install(desktop));
            Installer.Launch();
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't install: {ex.Message}";
            InstallButton.Content = "Try again";
            InstallButton.IsEnabled = true;
            DesktopCheck.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
