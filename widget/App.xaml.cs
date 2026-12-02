using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace UpJira.Widget;

public partial class App : Application
{
    static App()
    {
        // Fechas en formato argentino (dd/MM/yyyy) en el selector y los textos, aunque Windows esté en inglés.
        var spanish = CultureInfo.GetCultureInfo("es-AR");
        CultureInfo.DefaultThreadCurrentCulture = spanish;
        CultureInfo.DefaultThreadCurrentUICulture = spanish;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(spanish.IetfLanguageTag)));
    }

    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Una sola libreta abierta: el acceso directo de inicio y un doble clic no abren dos ventanas.
        _single = new Mutex(true, "UpJira.Widget.Single", out var first);
        if (!first)
        {
            Shutdown();
            return;
        }
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
