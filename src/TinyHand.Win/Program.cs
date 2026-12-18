using System.Security.Principal;
using System.Windows.Forms;
using System.Windows.Threading;

namespace TinyHand;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool background = args is ["--background"];
        string? text = args is [var first] && !background ? first : null;
        if (args.Length > 1 || text is not null && !Command.TryParse(text, out _))
        {
            MessageBox.Show(UiText.Get("Use a tinyhand:// command, settings, or --background."), "TinyHand");
            return 2;
        }
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        string name = $"TinyHand.Win.{identity.User?.Value}.{process.SessionId}";
        using var instance = new Mutex(true, @"Local\" + name, out bool primary);
        if (!primary)
        {
            if (background)
                return 0;
            try { CommandPipe.Send(name, text ?? "open"); }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                MessageBox.Show(UiText.Format("Could not reach TinyHand: {0}", ex.Message), "TinyHand");
                return 1;
            }
            return 0;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        using var app = new TinyHandApp(new LocalFiles(LocalFiles.DefaultFolder));
        using var pipe = new CommandPipe(name,
            command => dispatcher.BeginInvoke(() => app.Handle(command)),
            error => dispatcher.BeginInvoke(() => app.Warn(error)));
        if (text is not null && Command.TryParse(text, out var initial))
            dispatcher.BeginInvoke(() => app.Handle(initial));
        else if (!background)
            dispatcher.BeginInvoke(() => app.Open(firstLaunch: true));
        dispatcher.BeginInvoke(new Action(async () => await app.CheckForUpdatesAsync()));
        Application.Run(app);
        return 0;
    }
}
