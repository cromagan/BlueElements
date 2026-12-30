// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using System.Text;
using System.Threading.Tasks;
using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Controls;

/// <summary>
/// Ein ComboBox-Control zur Anzeige und Verwaltung der zuletzt verwendeten Dateien.
/// </summary>
[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(ItemClicked))]
public sealed class LastFilesCombo : ComboBox, IHasSettings {

    #region Fields

    // Maximale Anzahl der anzuzeigenden Einträge.
    private const int MaxCount = 20;

    private volatile int _menuVersion;

    #endregion

    #region Constructors

    public LastFilesCombo() : base() {
        SetLastFilesStyle();
        RemoveAllowed = true;

        CustomContextMenuItems = new List<ListItem> {
            ItemOf("Dateipfad öffnen", QuickImage.Get(BlueBasics.Enums.ImageCode.Ordner), ContextMenu_OpenPath, true, string.Empty)
        }.AsReadOnly();
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gibt an, ob die Datei physisch existieren muss, um angezeigt zu werden.
    /// </summary>
    [DefaultValue(true)]
    public bool MustExist {
        get;
        set {
            if (field == value) { return; }
            field = value;
            GenerateMenu();
        }
    } = true;

    public List<string> Settings { get; } = [];

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SettingsLoaded { get; set; }

    /// <summary>
    /// Pfad zur Datei, in der die Historie gespeichert wird.
    /// </summary>
    [DefaultValue("")]
    public string SettingsManualFilename {
        get;
        set {
            if (field == value) { return; }
            field = value;
            this.LoadSettingsFromDisk(true);
            GenerateMenu();
        }
    } = string.Empty;

    public bool UsesSettings => true;

    #endregion

    #region Methods

    /// <summary>
    /// Fügt einen neuen Dateinamen zur Liste hinzu.
    /// </summary>
    public void AddFileName(string? fileName, string additionalText) {
        if (fileName is null) { return; }

        EnsureUniqueSettingsFilename();

        if (!MustExist || FileExists(fileName)) {
            this.SettingsAdd($"{fileName}|{additionalText}");
        }

        GenerateMenu();
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);
    }

    protected override void OnCreateControl() {
        base.OnCreateControl();
        EnsureUniqueSettingsFilename();
        this.LoadSettingsFromDisk(false);
        GenerateMenu();
    }

    protected override void OnItemClicked(ListItemEventArgs e) {
        base.OnItemClicked(e);
        if (e.Item?.KeyName is not { } keyName) { return; }

        var entry = Settings
            .Select(s => s.SplitAndCutBy("|"))
            .LastOrDefault(x => x.Length > 0 && x[0] == keyName);

        if (entry is not null) {
            var additional = entry.Length > 1 && !string.IsNullOrEmpty(entry[1]) ? entry[1] : string.Empty;
            AddFileName(keyName, additional);
        }

        Text = string.Empty;
    }

    protected override void OnItemRemoved(ListItemEventArgs e) {
        base.OnItemRemoved(e);
        if (e.Item?.KeyName is null) { return; }

        this.SettingsRemoveByKey(e.Item.KeyName, "|");
        GenerateMenu();
    }

    private void ContextMenu_OpenPath(object? sender, ContextMenuEventArgs e) {
        if (e.HotItem is ListItem ali) {
            ExecuteFile(ali.KeyName.FilePath());
        }
    }

    /// <summary>
    /// Generiert die Menüeinträge basierend auf den aktuellen Einstellungen.
    /// </summary>
    private void GenerateMenu() {
        var version = ++_menuVersion;
        ItemClear();
        Enabled = false;
        if (!SettingsLoaded || Settings.Count == 0 || IsDisposed || Disposing) { return; }

        var entries = Settings.ToArray().Reverse()
            .Select(static s => s.SplitAndCutBy("|"))
            .Where(static x => x.Length > 0 && !string.IsNullOrEmpty(x[0]))
            .DistinctBy(static x => x[0], MustExist ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        if (!MustExist) {
            FillMenu(entries.Take(MaxCount).ToList());
        } else if (IsHandleCreated) {
            _ = CheckFilesAsync(entries, version);
        }
    }

    private async Task CheckFilesAsync(IEnumerable<string[]> entries, int version) {
        var validEntries = await Task.Run(() => entries.TakeWhile(_ => version == _menuVersion && !IsDisposed && !Disposing)
            .Where(static x => FileExists(x[0])).Take(MaxCount).ToList()).ConfigureAwait(false);

        if (version != _menuVersion || !IsHandleCreated || IsDisposed || Disposing) { return; }
        try {
            await InvokeAsync(() => {
                if (version == _menuVersion && !IsDisposed && !Disposing) { FillMenu(validEntries); }
            }).ConfigureAwait(false);
        } catch (InvalidOperationException) when (!IsHandleCreated || IsDisposed || Disposing) {
            // Das Fenster wurde während der Prüfung geschlossen.
        }
    }

    private void FillMenu(List<string[]> validEntries) {
        var items = new List<ListItem>(validEntries.Count);

        for (var i = 0; i < validEntries.Count; i++) {
            var x = validEntries[i];
            var sb = new StringBuilder();

            sb.Append((i + 1).ToString3()).Append(": ");
            sb.Append(MustExist ? x[0].FileNameWithSuffix() : x[0]);

            if (x.Length > 1 && !string.IsNullOrEmpty(x[1])) {
                sb.Append(" - ").Append(x[1]);
            }

            items.Add(new TextListItem(sb.ToString(), x[0], null, false, true, string.Empty, i.ToString3()));
        }

        ItemAddRange(items);
        Enabled = validEntries.Count > 0;
    }


    /// <summary>
    /// Stellt sicher, dass die Historie pro umgebendem Form getrennt gespeichert wird.
    /// </summary>
    private void EnsureUniqueSettingsFilename() {
        if (SettingsManualFilename is { Length: > 0 }) { return; }
        if (FindForm() is not { } form) { return; }
        SettingsManualFilename = $"%appdocumentpath%\\{form.GetType().Name}_{Name}.ini";
    }

    private void SetLastFilesStyle() {
        if (DrawStyle == ComboboxDrawStyle.TextBox) { DrawStyle = ComboboxDrawStyle.Button; }
        if (string.IsNullOrEmpty(ImageCode)) { ImageCode = "Ordner"; }
        if (string.IsNullOrEmpty(Text)) { Text = "zuletzt geöffnete Dateien"; }
    }

    #endregion
}
