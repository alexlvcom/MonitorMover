using System.Diagnostics;
using System.Security.Principal;
using System.Xml.Linq;

namespace MonitorMover;

/// <summary>What <see cref="StartupManager.MigrateOnStart"/> must do on this launch.</summary>
public enum StartupMigration
{
    None,
    /// <summary>A Startup shortcut from an older setup: replace it with the logon task.</summary>
    ReplaceShortcut,
    /// <summary>The task is already right; only the leftover shortcut goes.</summary>
    RemoveShortcut,
    /// <summary>The task launches another copy; point it at this installed EXE.</summary>
    RetargetTask,
}

/// <summary>Reads and writes the scheduled task. Swapped for a fake in tests.</summary>
public interface IStartupTaskBackend
{
    /// <summary>The EXE the task launches, or null when there is no task.</summary>
    string? QueryCommand(string taskName);

    /// <summary>Creates or replaces the task. Returns an error message, or null on success.</summary>
    string? Register(string taskName, string xml);

    /// <summary>Deletes the task if it exists. Returns an error message, or null on success.</summary>
    string? Delete(string taskName);
}

/// <summary>
/// Start with Windows for an app that always runs as administrator. Windows does not elevate
/// programs it launches from the Run key or the Startup folder at sign-in, so the only silent way
/// to start Monitor Mover then is a Task Scheduler logon task with the highest run level.
/// Creating that task needs elevation, which the running app has and setup does not, so the
/// switch lives in Settings. Setup up to 1.3.6 made a Startup-folder shortcut instead; it still
/// counts as on, and the installed app replaces it with the task on its next start.
/// </summary>
public sealed class StartupManager
{
    public const string TaskName = "Monitor Mover";

    /// <summary>Shortcut names older setups and portable copies placed in the Startup folder.</summary>
    public static readonly string[] LegacyShortcutNames = ["Monitor Mover.lnk", "MonitorMover.lnk"];

    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private readonly IStartupTaskBackend _tasks;
    private readonly string[] _startupFolders;

    public StartupManager()
        : this(new SchtasksBackend(),
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup))
    {
    }

    /// <summary>Test seam: a fake task backend and temp folders instead of the real ones.</summary>
    public StartupManager(IStartupTaskBackend tasks, params string[] startupFolders)
    {
        _tasks = tasks;
        _startupFolders = startupFolders.Where(folder => !string.IsNullOrEmpty(folder)).ToArray();
    }

    public bool IsEnabled => _tasks.QueryCommand(TaskName) is { Length: > 0 } || LegacyShortcuts().Any();

    /// <summary>Turns autostart on or off for <paramref name="exePath"/>. Returns an error message, or null on success.</summary>
    public string? SetEnabled(bool enabled, string exePath)
    {
        var error = enabled
            ? _tasks.Register(TaskName, BuildTaskXml(exePath, CurrentUserName(), CurrentUserSid()))
            : _tasks.Delete(TaskName);
        if (error is not null) return error;

        // Either way the task is now the only registration: a leftover shortcut would start the
        // app although autostart is off, or a second time (with a UAC prompt) when it is on.
        return RemoveShortcuts();
    }

    /// <summary>The decision behind <see cref="MigrateOnStart"/>, kept pure for tests.</summary>
    public static StartupMigration Plan(bool shortcutExists, string? taskCommand, string exePath, bool isInstalledCopy)
    {
        // A development or portable build never takes over the user's autostart.
        if (!isInstalledCopy) return StartupMigration.None;

        var taskMatches = taskCommand is not null && string.Equals(
            Path.GetFullPath(taskCommand), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
        if (shortcutExists) return taskMatches ? StartupMigration.RemoveShortcut : StartupMigration.ReplaceShortcut;
        if (taskCommand is not null && !taskMatches) return StartupMigration.RetargetTask;
        return StartupMigration.None;
    }

    /// <summary>
    /// Runs once at startup: replaces an older setup's Startup shortcut with the logon task and
    /// keeps the task pointed at the installed EXE. Returns what it did, for the error log.
    /// </summary>
    public StartupMigration MigrateOnStart(string exePath, bool isInstalledCopy)
    {
        var plan = Plan(LegacyShortcuts().Any(), _tasks.QueryCommand(TaskName), exePath, isInstalledCopy);
        var error = plan switch
        {
            StartupMigration.ReplaceShortcut or StartupMigration.RetargetTask => SetEnabled(true, exePath),
            StartupMigration.RemoveShortcut => RemoveShortcuts(),
            _ => null,
        };
        if (error is not null) throw new InvalidOperationException(error);
        return plan;
    }

    /// <summary>
    /// The logon task: runs the EXE elevated in the user's own desktop session as soon as they
    /// sign in, on battery too, with no time limit and at normal priority (the default 7 is
    /// below normal, which would make window moves sluggish).
    /// </summary>
    public static string BuildTaskXml(string exePath, string userName, string userSid)
    {
        XNamespace ns = TaskNamespace;
        var task = new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "RegistrationInfo",
                new XElement(ns + "Author", AppInfo.DisplayName),
                new XElement(ns + "Description", $"Starts {AppInfo.DisplayName} when you sign in. Turn it off in {AppInfo.DisplayName} Settings."),
                new XElement(ns + "URI", @"\" + TaskName)),
            new XElement(ns + "Triggers",
                new XElement(ns + "LogonTrigger",
                    new XElement(ns + "Enabled", "true"),
                    new XElement(ns + "UserId", userName))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", userSid),
                    new XElement(ns + "LogonType", "InteractiveToken"),
                    new XElement(ns + "RunLevel", "HighestAvailable"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(ns + "StopIfGoingOnBatteries", "false"),
                new XElement(ns + "AllowHardTerminate", "false"),
                new XElement(ns + "StartWhenAvailable", "true"),
                new XElement(ns + "RunOnlyIfNetworkAvailable", "false"),
                new XElement(ns + "IdleSettings",
                    new XElement(ns + "StopOnIdleEnd", "false"),
                    new XElement(ns + "RestartOnIdle", "false")),
                new XElement(ns + "AllowStartOnDemand", "true"),
                new XElement(ns + "Enabled", "true"),
                new XElement(ns + "Hidden", "false"),
                new XElement(ns + "RunOnlyIfIdle", "false"),
                new XElement(ns + "WakeToRun", "false"),
                new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                new XElement(ns + "Priority", "5")),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", exePath),
                    new XElement(ns + "WorkingDirectory", Path.GetDirectoryName(exePath) ?? ""))));
        return new XDocument(new XDeclaration("1.0", "UTF-16", null), task).ToString();
    }

    /// <summary>The EXE a task definition launches, or null when it has none.</summary>
    public static string? CommandFromXml(string xml)
    {
        try
        {
            XNamespace ns = TaskNamespace;
            var command = XDocument.Parse(xml).Descendants(ns + "Exec").Elements(ns + "Command").FirstOrDefault()?.Value.Trim();
            return string.IsNullOrEmpty(command) ? null : Environment.ExpandEnvironmentVariables(command.Trim('"'));
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private IEnumerable<string> LegacyShortcuts() =>
        _startupFolders.SelectMany(folder => LegacyShortcutNames.Select(name => Path.Combine(folder, name))).Where(File.Exists);

    private string? RemoveShortcuts()
    {
        foreach (var shortcut in LegacyShortcuts().ToList())
        {
            try
            {
                File.Delete(shortcut);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Could not remove the Startup shortcut {shortcut}. {ex.Message}";
            }
        }

        return null;
    }

    private static string CurrentUserName() => WindowsIdentity.GetCurrent().Name;

    private static string CurrentUserSid() => WindowsIdentity.GetCurrent().User?.Value ?? CurrentUserName();
}

/// <summary>Task Scheduler through schtasks.exe and an XML definition: no COM interop, no extra packages.</summary>
public sealed class SchtasksBackend : IStartupTaskBackend
{
    public string? QueryCommand(string taskName)
    {
        var (exitCode, output) = Run("/Query", "/TN", taskName, "/XML");
        return exitCode == 0 ? StartupManager.CommandFromXml(output) : null;
    }

    public string? Register(string taskName, string xml)
    {
        var file = Path.Combine(Path.GetTempPath(), $"MonitorMover-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks reads the definition as UTF-16, matching its XML declaration.
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            var (exitCode, output) = Run("/Create", "/TN", taskName, "/XML", file, "/F");
            return exitCode == 0 ? null : $"Could not create the scheduled task \"{taskName}\". {output.Trim()}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not create the scheduled task \"{taskName}\". {ex.Message}";
        }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public string? Delete(string taskName)
    {
        if (Run("/Query", "/TN", taskName).ExitCode != 0) return null; // nothing to delete
        var (exitCode, output) = Run("/Delete", "/TN", taskName, "/F");
        return exitCode == 0 ? null : $"Could not delete the scheduled task \"{taskName}\". {output.Trim()}";
    }

    private static (int ExitCode, string Output) Run(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return (-1, "schtasks.exe did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15_000))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                return (-1, "schtasks.exe did not respond.");
            }

            return (process.ExitCode, output.Result + error.Result);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, ex.Message);
        }
    }
}
