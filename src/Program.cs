global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Threading;
global using System.Diagnostics;
global using Forms = System.Windows.Forms;
global using System.Text.Json;
class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if(args is ["--frames",var target,var nonce] && uint.TryParse(target,out var pid) && Guid.TryParseExact(nonce,"N",out var id))
        { Environment.ExitCode=FramesLive.Worker(pid,id).GetAwaiter().GetResult();return; }
        if(args is ["--enable-memory"] or ["--disable-memory"]){Environment.ExitCode=MemoryTask.Configure(args[0]=="--enable-memory");return;}
        if(args is ["--memory-worker"]){Environment.ExitCode=NativeRam.Worker();return;}
        if (args.Length is 5 or 6 && args[0] == "ddc" && args[2] is "read" or "test" or "write")
        {
            using var writer = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
            try { var code = byte.Parse(args[1]); if (code is 16 or 18 or 22 or 24 or 26 or 98 or 135) writer.Write(Ddc.Run(code, args[2] == "test", args[2] == "read" ? null : args[3], args[2] == "write" ? uint.Parse(args[4]) : null,args.Length==6?int.Parse(args[5]):0)); }
            catch (Exception e) { writer.Write(e.Message); }
            return;
        }
        if (Mutex.TryOpenExisting("BraBor.Desktop.Running",out var previous))
        {
            previous.Dispose();
            MessageBox.Show("Завершите BraBor через трей, чтобы обе программы не управляли подсветкой одновременно.", "Brenido");
            return;
        }
        using var ev = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Brenido.Reveal.19", out bool primary);
        if (!primary) { ev.Set(); return; }
        using var running=new Mutex(false,"Brenido.Desktop.Running");
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) => { e.Handled = true; MessageBox.Show(e.Exception.Message, "Brenido"); };
        try
        {
            var shell = new Shell(); app.MainWindow = shell;
            var wait = ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => app.Dispatcher.InvokeAsync(shell.Reveal), null, -1, false);
            if (args.Contains("--tray")) shell.Loaded += (_, _) => shell.Hide();
            app.Run(shell); wait.Unregister(null);
            if(shell.launchAfterExit is string path){
                ev.Dispose();running.Dispose();
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            }
        }
        catch (Exception e) { MessageBox.Show(e.Message, "Brenido"); }
    }
}

