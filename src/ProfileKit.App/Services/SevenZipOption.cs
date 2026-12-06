using Microsoft.UI.Xaml.Controls;
using ProfileKit.Core.Packaging;
using ProfileKit.Core.Text;

namespace ProfileKit.App.Services;

/// <summary>
/// Schalter „7-Zip (max. Kompression)“ neben der Ausgabe (Erfassen, Zusammenführen): nur aktiv, wenn ein .pkprofile
/// entsteht und 7-Zip gefunden wurde; die Wahl wird in <see cref="UiSettings.SevenZip"/> gemerkt.
/// </summary>
internal static class SevenZipOption
{
    public static void Init(CheckBox box, ComboBox output)
    {
        box.IsChecked = UiSettings.Load().SevenZip;
        Update(box, output);
    }

    public static void Update(CheckBox box, ComboBox output)
    {
        var available = SevenZip.IsAvailable;
        box.IsEnabled = available && output.SelectedIndex > 0;
        if (!available) Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(box, Localizer.T("ui-output-7z-missing"));
    }

    public static bool IsOn(CheckBox box) => box.IsEnabled && box.IsChecked == true;

    public static void Save(CheckBox box)
    {
        var settings = UiSettings.Load();
        var on = box.IsChecked == true;
        if (settings.SevenZip != on) (settings with { SevenZip = on }).Save();
    }
}
