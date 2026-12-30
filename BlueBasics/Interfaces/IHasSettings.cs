// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Interfaces;

public interface IHasSettings {

    #region Properties

    string Name { get; }
    List<string> Settings { get; }
    bool SettingsLoaded { get; set; }
    string SettingsManualFilename { get; set; }
    bool UsesSettings { get; }

    #endregion
}

public static class HasSettings {

    #region Methods

    public static string GetSettings(this IHasSettings settings, string tagname) {
        if (!settings.UsesSettings) { return string.Empty; }

        settings.LoadSettingsFromDisk(false);

        return settings.SettingsLoaded ? settings.Settings.TagGet(tagname).FromNonCritical() : string.Empty;
    }

    public static void LoadSettingsFromDisk(this IHasSettings settings, bool loadalways) {
        if (settings.SettingsLoaded && !loadalways) { return; }
        if (!settings.UsesSettings) { return; }

        var filename = settings.SettingsFileName();
        var result = IO.ReadAllBytes(filename, 0);
        settings.SettingsLoaded = result.IsSuccessful || result.FailedReason == IO.FileMissing ||
            (result.FailedReason == IO.DirectoryMissing && IO.DirectoryExists(filename.FilePath().PathParent()));
        if (!settings.SettingsLoaded) { return; }

        settings.Settings.Clear();
        if (result.Value is byte[] data) {
            var t = IO.DecodeText(data, Encoding.UTF8).RemoveChars("\n");
            settings.Settings.AddRange(t.SplitAndCutByCr());
        }
    }

    public static void SaveSettingsToDisk(this IHasSettings settings) {
        if (Develop.AllReadOnly || !settings.UsesSettings || !settings.SettingsLoaded) { return; }

        var filename = settings.SettingsFileName();
        var pf = filename.FilePath().NormalizePath();

        settings.SettingsLoaded = IO.CanWriteInDirectory(pf.PathParent()).IsSuccessful &&
            settings.Settings.WriteAllText(filename, Encoding.UTF8, false).IsSuccessful;
    }

    public static void SetSetting(this IHasSettings settings, string tagname, string value) {
        if (!settings.UsesSettings) { return; }
        settings.LoadSettingsFromDisk(true);
        if (!settings.SettingsLoaded) { return; }

        if (settings.GetSettings(tagname) != value) {
            settings.Settings.TagSet(tagname, value.ToNonCritical());
            settings.SaveSettingsToDisk();
        }
    }

    /// <summary>
    /// Fügt dem Settings eine Datei am Ende hinzu.
    /// Falls die Einstellung vorher schon vorhanden ist, wird diese entfernt.
    /// Perfekt für Auflistungen.
    /// </summary>
    /// <param name="settings"></param>
    /// <param name="s"></param>
    public static void SettingsAdd(this IHasSettings settings, string s) {
        if (!settings.UsesSettings) { return; }
        settings.LoadSettingsFromDisk(true);
        if (!settings.SettingsLoaded) { return; }

        s = s.Replace("\r", string.Empty).Replace("\n", string.Empty);

        if (settings.Settings.Count > 0 && settings.Settings[^1] == s) { return; }

        if (settings.Settings.Count > 0) { settings.Settings.RemoveString(s, false); }
        settings.Settings.Add(s);

        settings.SaveSettingsToDisk();
    }

    /// <summary>
    /// Entfernt einen Setting-Eintrag anhand des Tagnamens komplett aus der Settings-Liste.
    /// </summary>
    public static void SettingsRemove(this IHasSettings settings, string tagname) {
        if (!settings.UsesSettings || string.IsNullOrEmpty(tagname)) { return; }
        settings.LoadSettingsFromDisk(true);
        if (!settings.SettingsLoaded) { return; }

        var count = settings.Settings.Count;
        for (var z = count - 1; z >= 0; z--) {
            var line = settings.Settings[z].AsSpan();
            var end = line.IndexOfAny(':', '=');
            if (end > 0 && line[..end].Trim().Equals(tagname, StringComparison.OrdinalIgnoreCase)) {
                settings.Settings.RemoveAt(z);
            }
        }

        if (settings.Settings.Count != count) { settings.SaveSettingsToDisk(); }
    }

    /// <summary>
    /// Entfernt einen konkreten Wert aus der Settings-Liste (case-insensitive).
    /// </summary>
    public static void SettingsRemoveValue(this IHasSettings settings, string value) {
        if (!settings.UsesSettings) { return; }
        settings.LoadSettingsFromDisk(true);
        if (!settings.SettingsLoaded) { return; }

        var count = settings.Settings.Count;
        settings.Settings.RemoveString(value, false);
        if (settings.Settings.Count != count) { settings.SaveSettingsToDisk(); }
    }

    /// <summary>
    /// Entfernt alle Einträge, bei denen der per Trennzeichen getrennte vordere Teil
    /// mit dem angegebenen Schlüssel übereinstimmt (case-insensitive).
    /// </summary>
    public static void SettingsRemoveByKey(this IHasSettings settings, string key, string separator) {
        if (!settings.UsesSettings) { return; }
        settings.LoadSettingsFromDisk(true);
        if (!settings.SettingsLoaded) { return; }

        var count = settings.Settings.Count;
        for (var z = count - 1; z >= 0; z--) {
            var parts = settings.Settings[z].SplitAndCutBy(separator);
            if (parts.GetUpperBound(0) >= 0 && string.Equals(parts[0], key, StringComparison.OrdinalIgnoreCase)) {
                settings.Settings.RemoveAt(z);
            }
        }

        if (settings.Settings.Count != count) { settings.SaveSettingsToDisk(); }
    }

    private static string SettingsFileName(this IHasSettings settings) {
        if (!settings.UsesSettings) { return string.Empty; }

        return !string.IsNullOrEmpty(settings.SettingsManualFilename) ?
            settings.SettingsManualFilename.NormalizeFile() :
            $"%appdocumentpath%\\{settings.Name}.ini".NormalizeFile();
    }

    #endregion
}