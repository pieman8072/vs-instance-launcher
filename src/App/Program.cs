using VSLauncher.Core;

namespace VSInstanceLauncher;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // CI: VSInstanceLauncher.exe --selftest <results file>
        if (args.Length >= 2 && args[0].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            return SelfTest.Run(args[1]);

        var store = new InstanceStore(LauncherConfig.Load());

        // Desktop shortcuts: VSInstanceLauncher.exe --launch "<instance name>"
        if (args.Length >= 2 && args[0].Equals("--launch", StringComparison.OrdinalIgnoreCase))
        {
            var inst = store.Find(args[1]);
            if (inst == null)
            {
                Ui.Error(null, $"There's no instance called \"{args[1]}\" any more. Open the launcher to see your instances.");
                return 1;
            }
            return Ui.TryLaunch(null, store, inst) ? 0 : 1;
        }

        Application.Run(new MainForm(store));
        return 0;
    }
}
