using System.Globalization;
using System.Windows;
namespace MarketplaceDesktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        base.OnStartup(e);
    }
}
