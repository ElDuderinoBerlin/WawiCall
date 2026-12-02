using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace WawiCallPro.App.Hosting;

internal static class LogFileLauncher
{
    internal static bool Open(string path, int line)
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var programFiles = Environment.GetFolderPath(folder);
            if (programFiles.Length == 0) continue;
            var editor = Path.Combine(programFiles, "Notepad++", "notepad++.exe");
            if (File.Exists(editor) && TryStart(editor, "-n" + line.ToString(CultureInfo.InvariantCulture), path))
                return true;
        }

        return TryStart(Path.Combine(Environment.SystemDirectory, "notepad.exe"), path);
    }

    private static bool TryStart(string application, params string[] arguments)
    {
        var start = new ProcessStartInfo(application) { UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { return false; }
    }
}
