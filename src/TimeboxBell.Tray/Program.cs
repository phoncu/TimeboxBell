using TimeboxBell.Core;
using TimeboxBell.Windows;

namespace TimeboxBell.Tray;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();

        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            MessageBox.Show(
                "TimeboxBell už běží (ikona v oznamovací oblasti nebo konzolová aplikace).\n\nDruhá instance by zvonila podruhé, proto se nespustí.",
                "TimeboxBell",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return 3;
        }

        TimeboxBellSettings settings;
        try
        {
            settings = SettingsLoader.Load(SettingsLoader.DefaultPath);
        }
        catch (SettingsException ex)
        {
            MessageBox.Show(
                $"{ex.Message}\n\nOpravte soubor a spusťte TimeboxBell znovu.",
                "TimeboxBell – chyba v nastavení",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }

        // Blokování spánku patří vláknu – TrayApplication ho získává i uvolňuje ve vlákně UI, které běží
        // celou dobu. PreventSleep z nastavení se tu nepoužívá: režim se volí v menu a po startu je vše zapnuté.
        using var app = new TrayApplication(
            settings, TimeProvider.System, new WindowsSoundOutput(), SleepBlocker.Acquire, new UserStateStore(UserStateStore.DefaultPath));
        app.Start();
        Application.Run(app);

        return 0;
    }
}
