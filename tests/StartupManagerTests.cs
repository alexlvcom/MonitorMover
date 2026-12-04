using System.IO;
using System.Xml.Linq;
using MonitorMover;

/// <summary>Start with Windows, against a fake task backend and temp folders: never the real Task Scheduler or Startup folder.</summary>
internal static class StartupManagerTests
{
    private const string Exe = @"C:\Users\someone\AppData\Local\Programs\Monitor Mover\MonitorMover.exe";
    private const string OtherExe = @"D:\portable\MonitorMover.exe";

    private sealed class FakeTasks : IStartupTaskBackend
    {
        public string? Xml;
        public string? FailWith;

        public string? QueryCommand(string taskName) => Xml is null ? null : StartupManager.CommandFromXml(Xml);
        public string? Register(string taskName, string xml) { if (FailWith is not null) return FailWith; Xml = xml; return null; }
        public string? Delete(string taskName) { if (FailWith is not null) return FailWith; Xml = null; return null; }
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }

    public static void Run()
    {
        TaskDefinitionRunsElevatedAtSignIn();
        DecisionPlan();

        var user = Path.Combine(Path.GetTempPath(), "MonitorMoverStartupTests", Guid.NewGuid().ToString("N"), "user");
        var common = Path.Combine(Path.GetDirectoryName(user)!, "common");
        Directory.CreateDirectory(user);
        Directory.CreateDirectory(common);
        try
        {
            var tasks = new FakeTasks();
            var manager = new StartupManager(tasks, user, common);
            Check(!manager.IsEnabled, "nothing registered is off");

            File.WriteAllText(Path.Combine(user, "Monitor Mover.lnk"), "");
            Check(manager.IsEnabled, "a Startup shortcut from an older setup counts as on");

            Check(manager.MigrateOnStart(Exe, isInstalledCopy: true) == StartupMigration.ReplaceShortcut, "installed app replaces the shortcut");
            Check(StartupManager.CommandFromXml(tasks.Xml!) == Exe && Directory.GetFiles(user).Length == 0 && manager.IsEnabled,
                "migration keeps autostart on through the task, with no shortcut left");

            File.WriteAllText(Path.Combine(common, "MonitorMover.lnk"), "");
            Check(manager.SetEnabled(false, Exe) is null && !manager.IsEnabled && tasks.Xml is null && Directory.GetFiles(common).Length == 0,
                "turning off deletes the task and every shortcut");

            File.WriteAllText(Path.Combine(user, "Monitor Mover.lnk"), "");
            Check(manager.MigrateOnStart(OtherExe, isInstalledCopy: false) == StartupMigration.None && tasks.Xml is null,
                "a development build leaves the shortcut and task alone");

            tasks.FailWith = "Access is denied.";
            Check(manager.SetEnabled(true, Exe) == "Access is denied." && File.Exists(Path.Combine(user, "Monitor Mover.lnk")),
                "a failed task registration reports the error and keeps the shortcut");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(user)!, recursive: true);
        }
    }

    private static void TaskDefinitionRunsElevatedAtSignIn()
    {
        var xml = StartupManager.BuildTaskXml(Exe, @"PC\someone", "S-1-5-21-1-2-3-1001");
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var task = XDocument.Parse(xml).Root!;
        string Value(params string[] path) => path.Aggregate((XElement?)task, (e, name) => e?.Element(ns + name))?.Value ?? "";

        Check(Value("Triggers", "LogonTrigger", "UserId") == @"PC\someone", "task starts at this user's sign-in");
        Check(Value("Principals", "Principal", "RunLevel") == "HighestAvailable"
              && Value("Principals", "Principal", "LogonType") == "InteractiveToken", "task runs elevated in the user's desktop session");
        Check(Value("Settings", "ExecutionTimeLimit") == "PT0S" && Value("Settings", "DisallowStartIfOnBatteries") == "false"
              && Value("Settings", "StopIfGoingOnBatteries") == "false" && Value("Settings", "StartWhenAvailable") == "true",
            "task has no time limit and runs on battery");
        Check(Value("Settings", "Priority") == "5", "task runs at normal priority");
        Check(StartupManager.CommandFromXml(xml) == Exe && Value("Actions", "Exec", "WorkingDirectory") == Path.GetDirectoryName(Exe),
            "task launches the given EXE from its folder");
        Check(StartupManager.CommandFromXml(StartupManager.BuildTaskXml(@"C:\a & b\<x>.exe", "u", "s")) == @"C:\a & b\<x>.exe",
            "task XML escapes the EXE path");
    }

    private static void DecisionPlan()
    {
        Check(StartupManager.Plan(true, null, Exe, true) == StartupMigration.ReplaceShortcut, "shortcut without task: replace");
        Check(StartupManager.Plan(true, Exe, Exe, true) == StartupMigration.RemoveShortcut, "shortcut beside the right task: remove it");
        Check(StartupManager.Plan(true, OtherExe, Exe, true) == StartupMigration.ReplaceShortcut, "shortcut beside a stale task: replace");
        Check(StartupManager.Plan(false, OtherExe, Exe, true) == StartupMigration.RetargetTask, "stale task: retarget to the installed EXE");
        Check(StartupManager.Plan(false, Exe.ToUpperInvariant(), Exe, true) == StartupMigration.None, "task path compare ignores case");
        Check(StartupManager.Plan(false, null, Exe, true) == StartupMigration.None, "autostart off stays off");
        Check(StartupManager.Plan(true, OtherExe, Exe, false) == StartupMigration.None, "dev build never takes over autostart");
    }
}
