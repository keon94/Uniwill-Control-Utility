// OpenChassis Setup.exe — compiled by build\pack.ps1 (csc.exe) with the packed MSI inside it.
// It installs the .NET 10 Desktop Runtime when it is missing, then runs that MSI, so both
// installers produce the same per-machine install. (vpk's own Setup.exe ignores the MSI:
// it installs per user, into %LOCALAPPDATA%, and never registers the engine service.)
//
//   Setup.exe [--silent]     exit code: the failing installer's, or 0
//
// Compiled against .NET Framework 4 with the framework csc (C# 5 syntax only).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup
{
    private const string AppName = "OpenChassis";
    private const string RuntimeUrl = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";
    private const int RebootRequired = 3010;
    private const int RebootStarted = 1641;
    private const int UserCancelled = 1602;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        bool silent = args.Contains("--silent", StringComparer.OrdinalIgnoreCase);
        string folder = Path.Combine(Path.GetTempPath(), "OpenChassis-Setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            RefuseNextToUcu();
            Directory.CreateDirectory(folder);
            if (!HasDesktopRuntime())
                InstallRuntime(Path.Combine(folder, "windowsdesktop-runtime.exe"), silent);

            string msi = Path.Combine(folder, "OpenChassis.msi");
            using (Stream packed = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.msi"))
                Write(msi, packed.CopyTo);

            int code = Run(msi, "msiexec.exe", "/i \"" + msi + "\"" + (silent ? " /qn /norestart" : ""));
            return code == RebootRequired || code == RebootStarted ? 0 : code; // msiexec reports its own errors
        }
        catch (Exception ex)
        {
            if (!silent)
                MessageBox.Show(ex.GetBaseException().Message, AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// OpenChassis began as a fork of Uniwill Control Utility, whose service writes to the same
    /// embedded controller: with both installed, each would undo what the other set.
    private static void RefuseNextToUcu()
    {
        using (RegistryKey service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\UCUEngine"))
            if (service != null)
                throw new InvalidOperationException("Uniwill Control Utility is installed, and it controls the same hardware. " +
                    "Remove it in Windows Settings > Apps, then run this setup again. Its settings stay on this PC.");
    }

    private static bool HasDesktopRuntime()
    {
        string shared = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"dotnet\shared\Microsoft.WindowsDesktop.App");
        return Directory.Exists(shared) && Directory.GetDirectories(shared, "10.*").Length > 0;
    }

    private static void InstallRuntime(string installer, bool silent)
    {
        Action download = delegate
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var client = new WebClient())
            using (Stream body = client.OpenRead(RuntimeUrl))
                Write(installer, body.CopyTo);
        };

        if (silent)
            download();
        else
            WaitWithMessage("Downloading the .NET 10 Desktop Runtime from Microsoft...", download);

        int code = Run(installer, installer, "/install /norestart " + (silent ? "/quiet" : "/passive"));
        if (code == UserCancelled)
            throw new OperationCanceledException("Setup was cancelled. " + AppName + " needs the .NET 10 Desktop Runtime.");
        if (code != 0 && code != RebootRequired && code != RebootStarted)
            throw new InvalidOperationException("The .NET 10 Desktop Runtime could not be installed (code " + code + ").");
    }

    private static void Write(string path, Action<Stream> copyTo)
    {
        using (var file = new FileStream(path, FileMode.CreateNew))
            copyTo(file);
    }

    /// Runs an installer and waits. Setup is elevated and its files are in the user's temp
    /// folder, so the file stays open, readable only, until the installer is done with it.
    private static int Run(string held, string program, string arguments)
    {
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (Process process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false }))
        {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    private static void WaitWithMessage(string message, Action work)
    {
        using (var form = new Form())
        {
            form.Text = AppName + " Setup";
            form.ClientSize = new Size(420, 90);
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.ControlBox = false;
            form.Controls.Add(new Label { Text = message, Left = 16, Top = 16, Width = 388 });
            form.Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Left = 16, Top = 46, Width = 388, Height = 20 });

            Task task = null;
            form.Shown += delegate
            {
                task = Task.Factory.StartNew(work);
                task.ContinueWith(delegate { form.Close(); }, TaskScheduler.FromCurrentSynchronizationContext());
            };
            form.ShowDialog();
            task.Wait(); // rethrows a failed download
        }
    }
}
