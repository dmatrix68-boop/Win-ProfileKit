using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using ProfileKit.Core.Text;

namespace ProfileKit.App.Pages;

/// <summary>Über Win-ProfileKit: Autor, Version, Links, Lizenzen, Mitwirkende.</summary>
public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = Localizer.T("ui-about-version", AppVersion);
        var logo = Path.Combine(AppContext.BaseDirectory, "profilekit.png");
        if (File.Exists(logo)) Logo.Source = new BitmapImage(new Uri(logo));
    }

    /// <summary>Version der Oberfläche (beim Release aus dem Tag gesetzt), ohne Commit-Anhang.</summary>
    public static string AppVersion
    {
        get
        {
            var info = typeof(AboutPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                       ?? typeof(AboutPage).Assembly.GetName().Version?.ToString() ?? "?";
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
    }
}
