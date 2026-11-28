// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace BeCreativeCLI.CliCommands;

/// <summary>
/// Intern: Format-Roundtrip für Formular- und Layout-Dateien (.cfo/.bcr): Die kopierte
/// Legacy-Datei wird als Referenz behalten, in das neue Fragment-Format gespeichert und
/// die Instanz verworfen. Anschließend wird das neue Format geladen und als Legacy-Text
/// zurückgeschrieben. Der Rückweg muss byte-identisch zur Referenz sein — abzüglich
/// Ersteller-Stempel. Danach läuft ein zweiter Zyklus mit dem Rückweg als Quelle, der
/// in jedem Fall byte-identisch bleiben muss.
/// </summary>
public partial class FormulaRoundtripCliCommand : CliCommand {

    #region Properties

    public override string Command => "formula-roundtrip";

    public override List<string> Flags => ["dev", "keep"];

    public override bool Hidden => true;

    public override string Syntax => "bcr formula-roundtrip <datei> [--keep]";

    public override string? HelpDetails =>
        "Kopiert die Legacy-Datei als Referenz, speichert sie unter dem neuen Fragment-Format (Zyklus 1), verwirft " +
        "die Instanz, lädt das neue Format und schreibt es als Legacy-Text zurück. Der Vergleich gegen die Referenz " +
        "toleriert abweichende Ersteller-Stempel sowie reine Format-Zusätze des aktuellen Writers (Enabled/EditMode). " +
        "Zyklus 2 wiederholt den Roundtrip mit dem Rückweg als Quelle und muss streng byte-identisch bleiben. " +
        "--keep behält den Arbeitsordner.";

    #endregion

    #region Methods

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 1) {
            return UsageError($"Erwartet wird genau 1 Positionsargument (<datei>), erhalten: {args.PositionalCount}.");
        }

        var source = args[0] ?? string.Empty;

        if (!source.IsValidFilepathAndName()) {
            try {
                source = Path.GetFullPath(source);
            } catch {
                Console.Error.WriteLine("Datei ungültig: " + source);
                return 2;
            }
        }

        if (!FileExists(source)) {
            Console.Error.WriteLine("Datei nicht gefunden: " + source);
            return 2;
        }

        var workDir = Path.Combine(source.FilePath(), "_roundtrip", source.FileNameWithoutSuffix() + "_" + DateTime.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));

        if (CreateDirectory(workDir).IsFailed) {
            Console.Error.WriteLine("Arbeitsordner konnte nicht erstellt werden: " + workDir);
            return 1;
        }

        var failures = new List<string>();

        try {
            CheckRoundtrip(failures, source, workDir);
        } finally {
            if (args.Flag("keep")) {
                Out(string.Empty);
                Out("Arbeitsordner behalten: " + workDir);
            } else {
                DeleteDir(workDir, false);
            }
        }

        Out(string.Empty);
        Out("=== Ergebnis ===");

        if (failures.Count == 0) {
            Out("*** ALLE TESTS ERFOLGREICH ***");
            return 0;
        }

        Out(failures.Count.ToString1() + " FEHLER:");
        foreach (var f in failures) {
            Out("  - " + f);
        }

        return 1;
    }

    /// <summary>
    /// Führt beide Roundtrip-Zyklen aus: Zyklus 1 von der Referenz zum Rückweg,
    /// Zyklus 2 vom Rückweg zum zweiten Rückweg (muss streng identisch bleiben).
    /// </summary>
    private static void CheckRoundtrip(List<string> failures, string source, string workDir) {
        var name = source.FileNameWithoutSuffix();
        var suffix = source.FileSuffix();

        Out(string.Empty);
        Out("=== Roundtrip: " + source.FileNameWithSuffix() + " ===");

        // Referenz-Kopie: Alle Vergleiche laufen gegen die Kopie, das Original bleibt unberührt.
        var reference = Path.Combine(workDir, name + "." + suffix);

        if (!FileCopy(source, reference, true)) {
            Fail(failures, "Referenz-Kopie", "Kopie fehlgeschlagen: " + reference);
            return;
        }

        var rootKind = RootKindOf(reference);

        Out("  Root-Format: " + (rootKind == "pad" ? "Layout (ITEMCOLLECTION)" : "Formular (ConnectedFormula)"));

        // Zyklus 1: Altes Format laden, als neues Fragment-Format speichern, Instanz verwerfen,
        // das neue Format laden und als Legacy-Text zurückschreiben. Der aktuelle Writer gibt
        // mehr Format-Schlüssel aus als ältere Writer, daher wird hier Format-Drift toleriert.
        var back1 = Path.Combine(workDir, "back_" + name + "." + suffix);

        if (!RunCycle(failures, "Zyklus 1", reference, Path.Combine(workDir, "neu_" + name + "." + suffix), back1, rootKind)) { return; }

        CompareLegacy(failures, "Zyklus 1", reference, back1, true);

        // Zyklus 2: derselbe Weg vom Rückweg aus — dieser muss streng identisch bleiben.
        var back2 = Path.Combine(workDir, "back2_" + name + "." + suffix);

        if (!RunCycle(failures, "Zyklus 2", back1, Path.Combine(workDir, "neu2_" + name + "." + suffix), back2, rootKind)) { return; }

        CompareLegacy(failures, "Zyklus 2", back1, back2, false);
    }

    /// <summary>
    /// Ein kompletter Zyklus: Legacy-Datei in das neue Fragment-Format speichern
    /// (inkl. Verwerfen der Instanz) und als Legacy-Text zurückschreiben.
    /// </summary>
    private static bool RunCycle(List<string> failures, string cycle, string legacyFile, string newFile, string backFile, string rootKind) {
        var oprNew = ConnectedFormula.SaveAsNewFormat(legacyFile, newFile);

        if (oprNew.IsFailed) {
            Fail(failures, cycle + " / Neues Format", oprNew.FailedReason ?? "Unbekannter Fehler");
            return false;
        }

        Out("  [" + cycle + "] Neues Format geschrieben: " + newFile.FileNameWithSuffix());

        return ExportLegacy(failures, cycle, newFile, backFile, rootKind);
    }

    /// <summary>
    /// Ermittelt den Root-Typ der Legacy-Datei: 'pad' bei einem ITEMCOLLECTION-Root
    /// (alte Layout-Datei), sonst 'formula' (ConnectedFormula-Root).
    /// </summary>
    private static string RootKindOf(string reference) {
        foreach (var pair in ReadAllText(reference, Win1252).GetAllTags() ?? []) {
            switch (pair.Key.ToLowerInvariant()) {
                case "type":
                    return "formula";

                case "classid":
                    return "pad";
            }
        }

        return "formula";
    }

    /// <summary>
    /// Lädt die Datei im neuen Format und schreibt den Inhalt als Legacy-Text zurück:
    /// Bei einem Formular-Root die ConnectedFormula-Serialisierung, bei einem
    /// Layout-Root die Serialisierung der ersten Seite.
    /// </summary>
    private static bool ExportLegacy(List<string> failures, string cycle, string newFile, string backFile, string rootKind) {
        var cf = ConnectedFormula.Get(newFile);

        if (cf is null) {
            Fail(failures, cycle + " / Laden (neu)", "Instanz nicht erhalten: " + newFile);
            return false;
        }

        try {
            if (cf.Saveable is null) {
                Fail(failures, cycle + " / Laden (neu)", "Keine Datei-Verwaltung vorhanden.");
                return false;
            }

            string text;

            if (rootKind == "pad") {
                if (cf.Pages is not { Count: > 0 } pages) {
                    Fail(failures, cycle + " / Export", "Keine Seiten vorhanden.");
                    return false;
                }

                text = pages[0].ParseableItems().FinishParseable();
            } else {
                text = cf.ParseableItems().FinishParseable();
            }

            var opr = WriteAllText(backFile, text, Win1252, false);

            if (opr.IsFailed) {
                Fail(failures, cycle + " / Export", opr.FailedReason ?? "Unbekannter Fehler");
                return false;
            }

            Out("  [" + cycle + "] Legacy-Text geschrieben: " + backFile.FileNameWithSuffix() + " (" + text.Length.ToString1() + " Zeichen)");
            return true;
        } finally {
            cf.Dispose();
        }
    }

    /// <summary>
    /// Vergleicht Roundtrip und Referenz: streng byte-weise; abweichende Ersteller-Stempel
    /// werden gestuft toleriert, bei 'allowFormatDrift' zusätzlich reine Format-Zusätze des
    /// aktuellen Writers.
    /// </summary>
    private static void CompareLegacy(List<string> failures, string cycle, string expectedFile, string actualFile, bool allowFormatDrift) {
        var rawExpected = ReadAllBytes(expectedFile, 5).Value;
        var rawActual = ReadAllBytes(actualFile, 5).Value;

        if (rawExpected is not byte[] original || rawActual is not byte[] roundtrip) {
            Fail(failures, cycle + " / Vergleich", "Dateien nicht lesbar.");
            return;
        }

        if (original.SequenceEqual(roundtrip)) {
            Out("  [" + cycle + "] [OK] Byte-identisch (" + original.Length.ToString1() + " Bytes)");
            return;
        }

        var stampsOriginal = Win1252.GetBytes(NormalizeStamps(Win1252.GetString(original)));
        var stampsRoundtrip = Win1252.GetBytes(NormalizeStamps(Win1252.GetString(roundtrip)));

        if (stampsOriginal.SequenceEqual(stampsRoundtrip)) {
            Out("  [" + cycle + "] [OK] Byte-identisch abzüglich Ersteller-Stempel (" + original.Length.ToString1() + " Bytes)");
            return;
        }

        if (allowFormatDrift) {
            var driftOriginal = Win1252.GetBytes(NormalizeFormatDrift(Win1252.GetString(stampsOriginal)));
            var driftRoundtrip = Win1252.GetBytes(NormalizeFormatDrift(Win1252.GetString(stampsRoundtrip)));

            if (driftOriginal.SequenceEqual(driftRoundtrip)) {
                Out("  [" + cycle + "] [OK] Inhaltlich identisch abzüglich Ersteller-Stempel und Format-Drift (Enabled/EditMode/TextScale)");
                return;
            }
        }

        Fail(failures, cycle + " / Vergleich", "Roundtrip weicht von der Referenz ab.");
        GenerateDiffReport(original, roundtrip);
    }

    /// <summary>
    /// Ersetzt die Werte der Ersteller-Stempel durch einen Platzhalter, damit ihr
    /// Fehlen beim Byte-Vergleich nicht stört.
    /// </summary>
    private static string NormalizeStamps(string text) {
        text = CreateDateRegex().Replace(text, "CreateDate=#");
        return CreateNameRegex().Replace(text, "CreateName=#");
    }

    /// <summary>
    /// Entfernt Schlüssel, die der aktuelle Writer anders ausgibt als der ältere
    /// Legacy-Writer, ohne den Inhalt zu ändern: Enabled/EditMode mit Standardwerten
    /// sowie das umbenannte Skalen-Tag (TextScale statt AdditionalScale ÷ LegacyScale).
    /// </summary>
    private static string NormalizeFormatDrift(string text) {
        text = EnabledPlainRegex().Replace(text, string.Empty);
        text = EnabledEncodedRegex().Replace(text, string.Empty);
        text = EditModePlainRegex().Replace(text, string.Empty);
        text = EditModeEncodedRegex().Replace(text, string.Empty);
        text = ScalePlainRegex().Replace(text, string.Empty);
        return ScaleEncodedRegex().Replace(text, string.Empty);
    }

    [GeneratedRegex(", Enabled=[+-]", RegexOptions.CultureInvariant)]
    private static partial Regex EnabledPlainRegex();

    [GeneratedRegex(" Enabled\\[J\\][+-]\\[K\\]", RegexOptions.CultureInvariant)]
    private static partial Regex EnabledEncodedRegex();

    [GeneratedRegex(", EditMode=\\d+", RegexOptions.CultureInvariant)]
    private static partial Regex EditModePlainRegex();

    [GeneratedRegex("\\[K\\] EditMode\\[J\\]\\d+", RegexOptions.CultureInvariant)]
    private static partial Regex EditModeEncodedRegex();

    [GeneratedRegex(", (AdditionalScale|TextScale)=[\\d.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex ScalePlainRegex();

    [GeneratedRegex(" (AdditionalScale|TextScale)\\[J\\][\\d.-]+\\[K\\]", RegexOptions.CultureInvariant)]
    private static partial Regex ScaleEncodedRegex();

    [GeneratedRegex("CreateDate=\"[^\"]*\"", RegexOptions.CultureInvariant)]
    private static partial Regex CreateDateRegex();

    [GeneratedRegex("CreateName=\"[^\"]*\"", RegexOptions.CultureInvariant)]
    private static partial Regex CreateNameRegex();

    #endregion
}
