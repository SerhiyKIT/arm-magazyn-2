using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace ArmHelper;

public partial class App : Application
{
    public static AppState State { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        var uk = new CultureInfo("uk-UA");
        CultureInfo.DefaultThreadCurrentCulture = uk;
        CultureInfo.DefaultThreadCurrentUICulture = uk;
        Thread.CurrentThread.CurrentCulture = uk;
        Thread.CurrentThread.CurrentUICulture = uk;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(uk.IetfLanguageTag)));

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show("Сталася помилка:\n" + ex.Exception.Message, "Мій магазин",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };

        State = new AppState();
        base.OnStartup(e);
    }
}
