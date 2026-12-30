// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueControls.EventArgs;
using Microsoft.Win32;
using System.IO;
using System.IO.Enumeration;
using System.Threading.Tasks;
using System.Windows.Forms;
using static BlueBasics.ClassesStatic.IO;
using Formats = BlueBasics.Classes.Formats;

namespace BlueControls.Controls;

public sealed partial class FileExplorer : GenericControlReciver {

    #region Fields

    // Der UI-Thread verwaltet die Einträge und Warteschlangen. QuickImage-Symbole bleiben im gemeinsamen Cache.
    private readonly Dictionary<string, (LinkedListNode<BitmapListItem> Node, Bitmap? Thumbnail)> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WatcherChangeTypes> _changes = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<BitmapListItem> _pendingThumbnails = [];
    private System.Timers.Timer? _chkFolder;
    private bool _directoryExists;
    private string _filter = "*";
    private string _previousDirectory = string.Empty;
    private FileSystemWatcher? _watcher;
    private string _workingDirectory = string.Empty;

    #endregion

    #region Constructors

    public FileExplorer() : base(false, false, false) {
        InitializeComponent();
        lsbFiles.CustomContextMenuItems = new([
            ItemOf("Umbenennen", ImageCode.Stift, Contextmenu_Rename, true),
            ItemOf("Löschen", ImageCode.Kreuz, Contextmenu_Delete, true),
            Separator(),
            ItemOf("Im Explorer öffnen", ImageCode.Ordner, Contextmenu_OpenExplorer, true)
        ]);
        _chkFolder = CreateTimer(50, ChkFolder_Tick);
        ThumbGenerator.RunWorkerCompleted += ThumbGenerator_RunWorkerCompleted;
    }

    #endregion

    #region Events

    public event EventHandler<ListItemEventArgs>? ItemClicked;

    #endregion

    #region Properties

    [DefaultValue(true)]
    public bool AllowDragDrop { get; set; } = true;

    [DefaultValue(true)]
    public bool AllowEdit { get; set; } = true;

    [DefaultValue(true)]
    public bool AllowScreenshots { get; set; } = true;

    [DefaultValue(false)]
    public bool CreateDir { get; set; } = false;

    [DefaultValue(false)]
    public bool DeleteDir { get; set; } = false;

    [DefaultValue("")]
    public string Directory {
        get => IsDisposed ? string.Empty : field;
        set {
            if (IsDisposed) { return; }
            value = value.TrimEnd('\\') + "\\";

            if (value == "\\") { value = string.Empty; }

            value = value.NormalizePath();

            if (value.Equals(field, StringComparison.OrdinalIgnoreCase)) { return; }
            field = value;
            txbPfad.Text = field;

            ReloadDirectory();
        }
    } = string.Empty;

    [DefaultValue("")]
    public string DirectoryMin {
        get => IsDisposed ? string.Empty : field;
        set {
            if (IsDisposed) { return; }
            value = value.ToLowerInvariant().TrimEnd('\\') + "\\";

            if (value == "\\") { value = string.Empty; }

            value = value.NormalizePath();

            if (value == field) { return; }
            field = value;
            CheckButtons(_directoryExists);
        }
    } = string.Empty;

    [DefaultValue(true)]
    public bool DoDefaultHandling { get; set; } = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Filter {
        get => IsDisposed ? string.Empty : _filter;
        set {
            if (IsDisposed) { return; }

            if (string.IsNullOrWhiteSpace(value)) { value = "*"; }

            value = value.ToLowerInvariant();
            if (value == _filter) { return; }

            _filter = value;

            ReloadDirectory();
        }
    }

    public string Sort { get; } = "Name";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Var_Directory { get; init; } = string.Empty;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Var_DirectoryMin { get; init; } = string.Empty;

    #endregion

    #region Methods

    public static string GetStandardCommand(string extension) {
        // Standardwerte der Dateiendung und der zugehörigen Shell-Aktion.
        using var mainkey = Registry.ClassesRoot.OpenSubKey(extension);
        if (mainkey?.GetValue(string.Empty)?.ToString() is not { Length: > 0 } typeStr) { return string.Empty; }
        using var type = Registry.ClassesRoot.OpenSubKey(typeStr);
        using var shellKey = type?.OpenSubKey("shell");
        if (shellKey?.GetValue(string.Empty)?.ToString() is not { } shellCommandStr) { return string.Empty; }
        using var action = shellKey.OpenSubKey(shellCommandStr);
        using var exekey = action?.OpenSubKey("command");
        return exekey?.GetValue(string.Empty)?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Beendet die Ordnerüberwachung und gibt die Vorschaubilder frei.
    /// </summary>
    protected override void Dispose(bool disposing) {
        if (disposing) {
            // Ein Ordnerwechsel darf den Timer beim Schließen nicht neu starten.
            _chkFolder?.Dispose();
            _chkFolder = null;

            ReloadDirectory();
        }

        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);
        Skin.Draw_Back_Transparent(gr, ClientRectangle, this);
    }

    protected override void HandleChangesNow() {
        base.HandleChangesNow();
        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        RowsInputChangedHandled = true;

        if (Parents.Count > 0) {
            var tmpDirectory = string.Empty;
            var tmpDirectoryMin = string.Empty;

            if (RowSingleOrNull()?.CheckRow().PrepareFormulaFeedback.Variables is { } list) {
                tmpDirectory = list.ReplaceInText(Var_Directory);
                tmpDirectoryMin = list.ReplaceInText(Var_DirectoryMin);
            }

            Directory = tmpDirectory;
            DirectoryMin = tmpDirectoryMin;
        }
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        base.OnEnabledChanged(e);
        CheckButtons(_directoryExists);
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        base.OnHandleCreated(e);
        if (Visible) { _chkFolder?.Start(); }
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        base.OnVisibleChanged(e);
        ReloadDirectory();
    }

    private static BitmapListItem? ReadChangedItem(string path, WatcherChangeTypes change, string filter, string sort) {
        if (change == WatcherChangeTypes.Deleted) { return null; }
        switch (GetFileSystemInfo(path)) {
            case DirectoryInfo:
                return CreateFolderItem(path);

            case FileInfo file when FileSystemName.MatchesSimpleExpression(filter, file.Name, true):
                return CreateFileItem(file, sort);

            default:
                return null;
        }
    }

    private static BitmapListItem? CreateFileItem(FileInfo fi, string sort) {
        // Versteckte Dateien bleiben sichtbar, Systemdateien und Thumbs.db nicht.
        if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.System) || fi.DirectoryName is not { } directory ||
            directory.FilePath() == "C:\\" || fi.Name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)) { return null; }

        var item = new BitmapListItem(QuickImage.Get(fi.FullName.FileType(), 64), fi.FullName, fi.FullName.FileNameWithoutSuffix(), string.Empty) {
            Padding = 6
        };
        switch (sort) {
            case "Größe":
                item.UserDefCompareKey = fi.Length.ToString("D20", System.Globalization.CultureInfo.InvariantCulture);
                break;

            case "Erstelldatum":
                item.UserDefCompareKey = fi.CreationTime.ToString9();
                break;

            default:
                item.UserDefCompareKey = SecondSortChar + item.Caption.ToUpperInvariant();
                break;
        }
        return item;
    }

    private static BitmapListItem? CreateFolderItem(string path) {
        if (path.EndsWith("\\$getcurrent", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("\\$recycle.bin", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("\\$recycle", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("\\system volume information", StringComparison.OrdinalIgnoreCase)) { return null; }

        return new BitmapListItem(QuickImage.Get("Ordner|64"), path, path.FileNameWithoutSuffix(), string.Empty) {
            Padding = 10,
            IsDirectory = true,
            UserDefCompareKey = FirstSortChar + path.ToUpperInvariant()
        };
    }

    private void btnAddScreenShot_Click(object sender, System.EventArgs e) {
        if (!AllowScreenshots || Develop.AllReadOnly || !_directoryExists) { return; }
        var dir = Directory;
        var i = ScreenShot.GrabArea(ParentForm);
        i.Screen?.Dispose();
        using var bmp = i.Area;
        if (bmp is null || IsDisposed || dir != Directory) { return; }

        var dateiPng = TempFile(dir, "Screenshot " + DateTime.Now.ToString4(), "PNG");
        using var memory = new MemoryStream();
        bmp.Save(memory, ImageFormat.Png);
        var result = WriteAllBytes(dateiPng, memory.ToArray(), false, false);
        if (result.IsFailed) {
            Forms.MessageBox.Show("Screenshot konnte nicht gespeichert werden.<br>" + result.FailedReason, ImageCode.Warnung, "Ok");
            return;
        }
        QueueChange(dateiPng, WatcherChangeTypes.Created);
    }

    private void btnExplorerÖffnen_Click(object sender, System.EventArgs e) => ExecuteFile(Directory);

    private void btnZurück_Click(object sender, System.EventArgs e) => Directory = Directory.PathParent(1);

    private void CheckButtons(bool directoryExists) {
        _directoryExists = directoryExists;
        var available = Enabled && directoryExists;
        txbPfad.Enabled = Enabled && DirectoryMin.Length == 0 && Var_Directory.Length == 0;
        lsbFiles.Enabled = available;
        btnAddScreenShot.Enabled = available && AllowScreenshots;
        btnExplorerÖffnen.Enabled = available;
        btnZurück.Enabled = available && !Directory.Equals(DirectoryMin, StringComparison.OrdinalIgnoreCase);
    }

    private void ChkFolder_Tick(object? sender, System.EventArgs e) {
        if (Ending || IsDisposed || Disposing || _chkFolder is not { Enabled: false } || !IsHandleCreated || InvokeRequired || !Visible) { return; }
        if (ThumbGenerator.IsBusy) { return; }
        if (_directoryExists) {
            StartNextBatch();
            return;
        }
        if (!Directory.IsValidFilePath()) { return; }

        _workingDirectory = Directory;
        var create = CreateDir && Enabled && RowsInputChangedHandled && FilterInputChangedHandled;
        ThumbGenerator.RunWorkerAsync((Directory, _filter, Sort, create, DeleteDir && Enabled));
    }

    private void Contextmenu_Delete(object? sender, ContextMenuEventArgs e) {
        if (!AllowEdit || Develop.AllReadOnly || e.HotItem is not BitmapListItem { IsDirectory: false } it || lsbFiles[it.KeyName] != it) { return; }
        if (FileDialogs.DeleteFile(it.KeyName, true)) { QueueChange(it.KeyName, WatcherChangeTypes.Deleted); }
    }

    private static void Contextmenu_OpenExplorer(object? sender, ContextMenuEventArgs e) {
        if (e.HotItem is not BitmapListItem it) { return; }

        ExecuteFile(it.KeyName);
    }

    private void Contextmenu_Rename(object? sender, ContextMenuEventArgs e) {
        if (!AllowEdit || Develop.AllReadOnly || e.HotItem is not BitmapListItem { IsDirectory: false } it || lsbFiles[it.KeyName] != it) { return; }

        var n = it.KeyName;
        var nn = InputBox.Show("Neuer Name:", n.FileNameWithoutSuffix(), Formats.TextFormat.Instance);
        if (string.IsNullOrWhiteSpace(nn) || nn == n.FileNameWithoutSuffix() || IsDisposed || lsbFiles[n] != it) { return; }
        if (nn.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || nn is "." or "..") {
            Forms.MessageBox.Show("Der Dateiname ist ungültig.", ImageCode.Warnung, "Ok");
            return;
        }

        nn = n.FilePath() + nn + Path.GetExtension(n);
        if (!MoveFile(n, nn, false)) {
            Forms.MessageBox.Show("Die Datei konnte nicht umbenannt werden.", ImageCode.Warnung, "Ok");
            return;
        }

        QueueChange(n, WatcherChangeTypes.Deleted);
        QueueChange(nn, WatcherChangeTypes.Created);
    }

    private FileSystemWatcher? CreateWatcher(string dir) {
        FileSystemWatcher? watcher = null;
        try {
            watcher = new FileSystemWatcher(dir) {
                InternalBufferSize = 64 * 1024,
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
                SynchronizingObject = this
            };
            watcher.Changed += Watcher_Changed;
            watcher.Created += Watcher_Changed;
            watcher.Deleted += Watcher_Changed;
            watcher.Renamed += Watcher_Changed;
            watcher.Error += Watcher_Error;
            watcher.EnableRaisingEvents = true;
            return watcher;
        } catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) {
            watcher?.Dispose();
            Develop.Message(ErrorType.Warning, this, ImageCode.Ordner, ex.Message);
            return null;
        }
    }

    private DragDropEffects CurrentState(DragEventArgs e) {
        if (!AllowDragDrop || Develop.AllReadOnly || !_directoryExists) { return DragDropEffects.None; }

        if ((ModifierKeys & Keys.Shift) == Keys.Shift && e.AllowedEffect.HasFlag(DragDropEffects.Move)) { return DragDropEffects.Move; }

        return e.AllowedEffect.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void lsbFiles_DragDrop(object sender, DragEventArgs e) {
        if (!AllowDragDrop) { return; }

        var tmp = CurrentState(e);

        if (tmp == DragDropEffects.None) { return; }
        e.Effect = DragDropEffects.None;
        var dir = Directory;
        if (CanWriteInDirectory(dir).IsFailed) {
            Forms.MessageBox.Show("Der Zielordner ist nicht beschreibbar.", ImageCode.Warnung, "Ok");
            return;
        }

        string[] files;

        try {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0) {
                Forms.MessageBox.Show("Fehler bei Drag/Drop,<br>nichts wurde verändert.", ImageCode.Warnung, "Ok");
                return;
            }
            files = dropped;
        } catch {
            Forms.MessageBox.Show("Fehler bei Drag/Drop,<br>nichts wurde verändert.", ImageCode.Warnung, "Ok");
            return;
        }

        if (!Array.TrueForAll(files, FileExists)) {
            Forms.MessageBox.Show("Fehler bei Drag/Drop,<br>nichts wurde verändert.", ImageCode.Warnung, "Ok");
            return;
        }

        foreach (var thisfile in files) {
            var f = TempFile(dir, thisfile.FileNameWithoutSuffix(), thisfile.FileSuffix());
            var transferred = tmp == DragDropEffects.Copy ? FileCopy(thisfile, f, false) : MoveFile(thisfile, f, false);
            QueueChange(f, WatcherChangeTypes.Created);
            if (tmp == DragDropEffects.Move) {
                QueueChange(thisfile, transferred ? WatcherChangeTypes.Deleted : WatcherChangeTypes.Changed);
            }
            if (!transferred) {
                Forms.MessageBox.Show("Übertragung fehlgeschlagen. Bitte Quelle und Ziel prüfen.", ImageCode.Warnung, "Ok");
                return;
            }
        }
        e.Effect = tmp;
    }

    private void lsbFiles_DragEnter(object sender, DragEventArgs e) {
        if (!AllowDragDrop) { e.Effect = DragDropEffects.None; return; }

        var tmp = CurrentState(e);

        if (e.AllowedEffect.HasFlag(tmp)) {
            e.Effect = tmp;
            return;
        }

        e.Effect = DragDropEffects.None;
    }

    private void lsbFiles_ItemClicked(object sender, ListItemEventArgs e) {
        OnItemClicked(e);

        if (!DoDefaultHandling || IsDisposed || e.Item is not BitmapListItem it || lsbFiles[it.KeyName] != it) { return; }
        if (it.IsDirectory) {
            Directory = it.KeyName;
            return;
        }

        switch (it.KeyName.FileType()) {
            case FileFormat.Image:
                var l = new List<string>();
                foreach (var thisS in lsbFiles.Items) {
                    if (thisS is BitmapListItem { IsDirectory: false } && thisS.KeyName.FileType() == FileFormat.Image) {
                        l.Add(thisS.KeyName);
                    }
                }
                var no = l.IndexOf(it.KeyName);
                if (no > -1) {
                    var d = new PictureView(l, true, it.KeyName.FilePath(), no) {
                        WindowState = FormWindowState.Maximized
                    };
                    d.Show();
                }
                return;

            case FileFormat.Textdocument:
                ExecuteFile("Notepad.exe", $"\"{it.KeyName}\"");
                return;

            case FileFormat.Link:
                ExecuteFile(it.KeyName);
                return;
        }

        if (GetStandardCommand("." + it.KeyName.FileSuffix()).Length > 0) { ExecuteFile(it.KeyName); }
    }

    private void OnItemClicked(ListItemEventArgs e) {
        if (!IsDisposed) { ItemClicked?.Invoke(this, e); }
    }

    private void QueueChange(string path, WatcherChangeTypes change) {
        if (_chkFolder is null || IsDisposed || Disposing || !_directoryExists || !IsHandleCreated || _workingDirectory.Length == 0 ||
            !path.StartsWith(_workingDirectory, StringComparison.OrdinalIgnoreCase)) { return; }
        var name = path.AsSpan(_workingDirectory.Length);
        if (name.IsEmpty || name.ContainsAny('\\', '/') || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)) { return; }

        // Die letzte Meldung bestimmt auch die Schreibweise bei einer Umbenennung.
        if (!_changes.Remove(path) && _entries.TryGetValue(path, out var entry)) {
            entry.Node.List?.Remove(entry.Node);
        }
        _changes.Add(path, change);
        if (_chkFolder.Enabled) { return; }
        _chkFolder.Interval = 120;
        _chkFolder.Start();
    }

    private void StartNextBatch() {
        // Zwischen zwei Vorschaupaketen haben Änderungen Vorrang.
        if (_changes.Count > 0 && _chkFolder is { Enabled: false }) {
            var changes = _changes.ToArray();
            _changes.Clear();
            ThumbGenerator.RunWorkerAsync((changes, _filter, Sort));
            return;
        }

        if (_pendingThumbnails.Count == 0) { return; }
        var batch = new BitmapListItem[Math.Min(16, _pendingThumbnails.Count)];
        for (var i = 0; i < batch.Length && _pendingThumbnails.First is { } first; i++) {
            batch[i] = first.Value;
            _pendingThumbnails.RemoveFirst();
        }
        ThumbGenerator.RunWorkerAsync(batch);
    }

    private void ApplyChanges(List<(string Path, BitmapListItem? Item)> updates, bool prioritizeThumbnails) {
        List<ListItem> removed = [];
        List<Bitmap>? release = null;
        List<ListItem> added = [];
        foreach (var (path, item) in updates) {
            if (_changes.ContainsKey(path)) { continue; }
            if (_entries.TryGetValue(path, out var existing)) {
                var previous = existing.Node.Value;
                existing.Node.List?.Remove(existing.Node);
                if (item is not null && previous.KeyName == item.KeyName && previous.IsDirectory == item.IsDirectory) {
                    previous.UserDefCompareKey = item.UserDefCompareKey;
                    if (!previous.IsDirectory) { _pendingThumbnails.AddFirst(existing.Node); }
                    continue;
                }

                _entries.Remove(path);
                removed.Add(previous);
                if (existing.Thumbnail is { } image) { (release ??= []).Add(image); }
            }
            if (item is null) { continue; }

            var node = new LinkedListNode<BitmapListItem>(item);
            _entries.Add(path, (node, null));
            if (!item.IsDirectory) {
                if (prioritizeThumbnails) { _pendingThumbnails.AddFirst(node); } else { _pendingThumbnails.AddLast(node); }
            }
            added.Add(item);
        }
        lsbFiles.Remove(removed);
        if (release is not null) {
            foreach (var image in release) { image.Dispose(); }
        }
        lsbFiles.ItemAddRange(added);
    }

    private void ReloadDirectory() {
        if (IsDisposed) { return; }
        if (InvokeRequired) {
            // Der Handle kann während des Ordnerwechsels verworfen werden.
            try { BeginInvoke(ReloadDirectory); } catch (InvalidOperationException) { }
            return;
        }
        if (_watcher is { } watcherToDispose) {
            _watcher = null;
            _ = Task.Run(watcherToDispose.Dispose);
        }

        if (ThumbGenerator is { IsBusy: true, CancellationPending: false }) { ThumbGenerator.CancelAsync(); }
        _changes.Clear();
        _pendingThumbnails.Clear();
        lsbFiles.ItemClear();
        foreach (var entry in _entries.Values) { entry.Thumbnail?.Dispose(); }
        _entries.Clear();
        _workingDirectory = string.Empty;
        if (_chkFolder is null) { return; }

        CheckButtons(false);
        _chkFolder.Stop();
        if (IsHandleCreated && Visible) {
            _chkFolder.Interval = 50;
            _chkFolder.Start();
        }
        Invalidate();
    }

    private List<(string Path, BitmapListItem? Item)> ReadChanges(KeyValuePair<string, WatcherChangeTypes>[] changes, string filter, string sort) {
        var updates = new List<(string Path, BitmapListItem? Item)>(changes.Length);
        for (var attempt = 0; attempt < 2; attempt++) {
            List<KeyValuePair<string, WatcherChangeTypes>>? retry = null;
            foreach (var change in changes) {
                if (ThumbGenerator.CancellationPending) { return updates; }
                try {
                    updates.Add((change.Key, ReadChangedItem(change.Key, change.Value, filter, sort)));
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
                    if (attempt == 0) { (retry ??= []).Add(change); }
                }
            }
            if (retry is null || ThumbGenerator.CancellationPending) { break; }

            // Für alle gesperrten Einträge nur einmal gemeinsam warten.
            System.Threading.Thread.Sleep(120);
            changes = [.. retry];
        }
        return updates;
    }

    private void ThumbGenerator_DoWork(object sender, DoWorkEventArgs e) {
        if (ThumbGenerator.CancellationPending) { return; }
        if (e.Argument is BitmapListItem[] batch) {
            GenerateThumbnails(batch);
            return;
        }
        if (e.Argument is (KeyValuePair<string, WatcherChangeTypes>[] changes, string pattern, string order)) {
            e.Result = ReadChanges(changes, pattern, order);
            return;
        }

        if (e.Argument is not (string dir, string filter, string sort, bool create, bool delete)) { return; }

        // Nur leere Verzeichnisse löschen. Die Leere wird beim Löschen selbst geprüft.
        if (delete && _previousDirectory.Length > 0 && !_previousDirectory.Equals(dir, StringComparison.OrdinalIgnoreCase)) {
            DeleteEmptyDir(_previousDirectory);
        }
        _previousDirectory = dir;

        if (create && CreateDirectory(dir).IsFailed) { return; }
        if (!DirectoryExists(dir) || ThumbGenerator.CancellationPending) { return; }

        // Änderungen bereits während des ersten Einlesens erfassen.
        ThumbGenerator.ReportProgress(0, CreateWatcher(dir));
        var allF = GetFileInfos(dir, filter);
        if (allF is null) { e.Result = false; return; }
        if (ThumbGenerator.CancellationPending) { return; }

        // Die ersten Dateiobjekte sofort, die übrigen gemeinsam übergeben.
        List<(string Path, BitmapListItem? Item)> updates = [];
        var firstBatch = true;
        foreach (var fi in allF) {
            if (ThumbGenerator.CancellationPending) { return; }
            if (CreateFileItem(fi, sort) is not { } item) { continue; }
            updates.Add((fi.FullName, item));
            if (firstBatch && updates.Count == 64) {
                ThumbGenerator.ReportProgress(1, updates);
                updates = new List<(string Path, BitmapListItem? Item)>(allF.Length - 64);
                firstBatch = false;
            }
        }

        // Verzeichnisobjekte ergänzen.
        foreach (var path in GetDirectories(dir)) {
            if (ThumbGenerator.CancellationPending) { return; }
            if (CreateFolderItem(path) is { } folder) { updates.Add((path, folder)); }
        }
        if (updates.Count > 0) { ThumbGenerator.ReportProgress(1, updates); }
    }

    private void GenerateThumbnails(BitmapListItem[] batch) {
        // Vorschaubilder im Hintergrund erstellen.
        var images = new Bitmap?[batch.Length];
        try {
            Parallel.For(0, batch.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, GenerateThumbnail);
            if (ThumbGenerator.CancellationPending) { return; }
            ThumbGenerator.ReportProgress(2, (batch, images));
            images = [];
        } finally {
            foreach (var image in images) { image?.Dispose(); }
        }

        void GenerateThumbnail(int i) {
            if (ThumbGenerator.CancellationPending) { return; }
            try {
                images[i] = WindowsThumbnailProvider.GetThumbnail(batch[i].KeyName, 64, 64, ThumbnailOptions.BiggerSizeOk);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) {
                // Bei einer fehlenden Vorschau bleibt das Dateisymbol sichtbar.
            }
        }
    }

    private void ThumbGenerator_ProgressChanged(object sender, ProgressChangedEventArgs e) {
        var current = !IsDisposed && !Disposing && _chkFolder is not null && !ThumbGenerator.CancellationPending &&
                      _workingDirectory.Length > 0 && _workingDirectory == Directory;
        if (e.ProgressPercentage == 0) {
            var watcher = e.UserState as FileSystemWatcher;
            if (!current) {
                watcher?.Dispose();
                return;
            }
            _watcher = watcher;
            CheckButtons(true);
        } else if (e.UserState is List<(string Path, BitmapListItem? Item)> updates) {
            if (current) { ApplyChanges(updates, false); }
        } else if (e.UserState is (BitmapListItem[] batch, Bitmap?[] images)) {
            for (var i = 0; i < batch.Length; i++) {
                var item = batch[i];
                var image = images[i];
                if (!current || item.IsDisposed || _changes.ContainsKey(item.KeyName) ||
                    !_entries.TryGetValue(item.KeyName, out var entry) || entry.Node.Value != item) {
                    image?.Dispose();
                    continue;
                }
                if (image is null && entry.Thumbnail is null) { continue; }
                _entries[item.KeyName] = (entry.Node, image);
                item.Bitmap = image ?? QuickImage.Get(item.KeyName.FileType(), 64);
                entry.Thumbnail?.Dispose();
            }
        }
    }

    private void ThumbGenerator_RunWorkerCompleted(object? sender, RunWorkerCompletedEventArgs e) {
        if (Ending || IsDisposed || Disposing || _chkFolder is null || !IsHandleCreated || !Visible) { return; }
        if (_workingDirectory.Length == 0) {
            _chkFolder.Start();
            return;
        }
        if (e.Error is { } error) { Develop.Message(ErrorType.Warning, this, ImageCode.Ordner, error.Message); }
        if (e.Error is not null || e.Cancelled || e.Result is false || !_directoryExists) {
            ReloadDirectory();
            if (_chkFolder is not null) { _chkFolder.Interval = 5000; }
            return;
        }
        if (e.Result is List<(string Path, BitmapListItem? Item)> updates) { ApplyChanges(updates, true); }
        StartNextBatch();
    }

    private void txbPfad_EnterKey(object sender, System.EventArgs? e) {
        if (IsDisposed) { return; }
        Directory = txbPfad.Text;
    }

    private void Watcher_Changed(object sender, FileSystemEventArgs e) {
        if (sender != _watcher) { return; }
        if (e is RenamedEventArgs renamed) { QueueChange(renamed.OldFullPath, WatcherChangeTypes.Deleted); }
        QueueChange(e.FullPath, e.ChangeType);
    }

    /// <summary>
    /// Nach einem Überwachungsfehler können Änderungen fehlen.
    /// </summary>
    private void Watcher_Error(object sender, System.IO.ErrorEventArgs e) {
        if (sender == _watcher) { ReloadDirectory(); }
    }

    #endregion
}
