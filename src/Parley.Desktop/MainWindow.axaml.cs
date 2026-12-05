using Avalonia.Controls;
using Parley.Desktop.Properties;

namespace Parley.Desktop;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = UiText.Get("AppTitle");
    }
}
