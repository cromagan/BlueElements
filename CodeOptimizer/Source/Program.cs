// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Text.Json.Nodes;
using System.Windows.Forms;

namespace CodeOptimizer;

internal static class Program {

    #region Methods

    /// <summary>
    /// Der Haupteinstiegspunkt der Anwendung. Ohne Argumente startet die Oberfläche;
    /// mit Argumenten läuft der Optimizer ohne Oberfläche: CodeOptimizer.exe &lt;Ordner&gt; &lt;Berichtsdatei&gt; &lt;Pluginname ...&gt;.
    /// </summary>
    [STAThread]
    private static void Main(string[] args) {
        if (args.Length > 0) {
            RunHeadless(args);
            return;
        }

        // DPI-Awareness MUSS vor allen anderen Application-Aufrufen stehen
        Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Develop.StartService();
        Application.Run(FormManager.Starter(typeof(OptimizerForm), typeof(OptimizerForm)));
    }

    /// <summary>
    /// Führt die übergebenen Plugins ohne Oberfläche auf dem Ordner aus und schreibt den Bericht in die Datei.
    /// "ALLE" wählt alle Plugins in Ausführungsreihenfolge; die Plugin-Einstellungen kommen aus der üblichen Einstellungsdatei.
    /// </summary>
    private static void RunHeadless(string[] args) {
        var reportFile = Path.GetFullPath(args.Length > 1 ? args[1] : "CodeOptimizer.report.txt");
        var report = new StringBuilder();

        try {
            if (args.Length < 2) { throw new IOException("Zu wenige Argumente: <Ordner> <Berichtsdatei> <Pluginname ...> erwartet."); }

            var rootPath = Path.GetFullPath(args[0]);

            if (!Directory.Exists(rootPath)) { throw new IOException("Ordner fehlt: " + rootPath); }

            var plugins = CodeOptimizerPlugin.AllPlugins.Instances.ToList();
            plugins.Sort();

            var wanted = args.Skip(2).ToList();
            var selected = wanted.Count == 1 && wanted[0] is "ALLE" or "ALL"
                ? plugins
                : plugins.Where(plugin => wanted.Contains(plugin.Name, StringComparer.OrdinalIgnoreCase)).ToList();

            LoadPluginSettings();

            report.AppendLine("Root: " + rootPath);
            report.AppendLine(selected.Count > 0
                ? "Plugins: " + string.Join(", ", selected.Select(static plugin => plugin.Name))
                : "Keine Plugin-Treffer: " + string.Join(", ", wanted));

            foreach (var plugin in selected) {
                report.AppendLine();

                try {
                    report.AppendLine(plugin.Execute(rootPath));
                } catch (Exception ex) {
                    report.AppendLine("=== " + plugin.Name + " ===");
                    report.AppendLine("Fehler: " + ex.GetType().Name + ": " + ex.Message);
                    report.AppendLine(ex.StackTrace);
                }
            }
        } catch (Exception ex) {
            report.AppendLine("Fehler: " + ex.GetType().Name + ": " + ex.Message);
            report.AppendLine(ex.StackTrace);
            Environment.ExitCode = 1;
        }

        var dir = Path.GetDirectoryName(reportFile);

        if (dir is { Length: > 0 }) { Directory.CreateDirectory(dir); }

        var saved = IO.WriteAllText(reportFile, report.ToString(), new UTF8Encoding(true), false);

        if (!saved.IsSuccessful) { Environment.ExitCode = 1; }
    }

    /// <summary>
    /// Übernimmt die Plugin-Einstellungen aus der üblichen Einstellungsdatei, wenn vorhanden.
    /// </summary>
    private static void LoadPluginSettings() {
        var file = Develop.AppPath() + "Settings\\CodeOptimizer.json";

        if (!IO.FileExists(file)) { return; }

        if (IO.ReadAllText(file).ParseAsJsonObject()["Plugins"] is not JsonObject plugins) { return; }

        foreach (var plugin in CodeOptimizerPlugin.AllPlugins.Instances) {
            if (plugins[plugin.KeyName] is JsonObject json) { plugin.LoadSettings(json); }
        }
    }

    #endregion
}
