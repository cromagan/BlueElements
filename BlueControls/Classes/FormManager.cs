// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Reflection;
using System.Threading;

using BlueControls.Controls.ConnectedFormula;

namespace BlueControls.Classes;

public class FormManager : System.Windows.Forms.ApplicationContext {

    #region Fields

    //public static dNewModeSelectionForm? NewModeSelectionForm = null;
    private static readonly object FormsLocker = new();

    private static FormManager? _current;

    private readonly int _mainThreadId = Thread.CurrentThread.ManagedThreadId;

    private Form? _lastStartForm;

    #endregion

    #region Events

    public static event EventHandler<EventArgs.FormEventArgs>? FormAdded;

    public static event EventHandler<EventArgs.FormEventArgs>? FormRemoved;

    #endregion

    #region Properties

    public static Type? FormBeforeEnd { get; set; }
    public static bool Running { get; private set; }

    /// <summary>
    /// Alle aktuell registrierten Formulare. Bei jeder Änderung wird die Auflistung
    /// vollständig ersetzt, damit sie ohne Sperrung sicher enumeriert werden kann.
    /// </summary>
    public static IReadOnlyList<Form> Forms { get; private set; } = [];

    #endregion

    //public delegate Form? dNewModeSelectionForm();

    #region Methods

    public static Form? OpenLastMenu() => CreateForm(FormBeforeEnd, _current);

    public static void RegisterForm(Form frm) {
        if (_current is null) {
            Develop.DebugError("FormManager nicht gestartert!");
            return;
        }
        _current.RegisterFormInternal(frm);
    }

    /// <summary>
    /// Führt die Start-Methode in einem eigenen STA-UI-Thread mit eigener Message-Loop
    /// aus — blockiert oder pausiert der Haupt-Thread, bleibt das Fenster bedienbar.
    /// Kehrt erst zurück, wenn das Formular erzeugt und registriert ist.
    /// </summary>
    public static void OpenInOwnThread(MethodInfo starter) {
        if (_current is null) {
            Develop.DebugError("FormManager nicht gestartert!");
            return;
        }

        var ready = new ManualResetEventSlim(false);
        var t = new Thread(OwnThreadLoop) {
            Name = "BlueControls eigener Fenster-Thread"
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start((starter, ready));
        ready.Wait();
    }

    /// <summary>
    /// Speichert alle offenen Dateien auf die Festplatte — Fire-and-Forget:
    /// Stößt das Speichern der Formulare (SaveableFile-Journale) und der Tabellen
    /// im Hintergrund an und kehrt sofort zurück. Warten ist nur beim Beenden und
    /// an kritischen Punkten nötig — dafür SaveAllFilesAndWait().
    /// </summary>
    public static void SaveAllFiles() {
        ConnectedFormula.SaveAll();
        Table.SaveAll();
    }

    /// <summary>
    /// Wie SaveAllFiles(), wartet aber auf alle angestoßenen Tabellen- und
    /// Formular-Speichervorgänge — für das Beenden und kritische Punkte.
    /// </summary>
    public static void SaveAllFilesAndWait() {
        ConnectedFormula.SaveAll();
        Table.SaveAll();

        ConnectedFormula.WaitAllSaved();
        Table.WaitAllSaved();
    }

    public static bool SaveEnd(Form? lastForm) {
        Develop.EndLog("SaveEnd: === START ===");
        List<Table> allTables;
        while (true) {
            Develop.EndLog("SaveEnd: Vor SaveAllFilesAndWait()");
            SaveAllFilesAndWait();
            Develop.EndLog("SaveEnd: Nach SaveAllFilesAndWait()");

            allTables = Table.AllInstances();
            var pending = allTables.Where(static t => !t.IsDisposed && t.SaveRequired).Select(static t => t.Filename)
                .Concat(ConnectedFormula.AllInstances().Where(static cf => !cf.IsDisposed && cf.SaveRequired).Select(static cf => cf.Filename));
            var files = string.Join("\r\n", pending);
            if (files.Length == 0) { break; }

            var choice = MessageBox.Show("Änderungen sind noch nicht gespeichert. Beim Beenden gehen sie möglicherweise verloren.\r\n\r\n" + files,
                ImageCode.Warnung, "Erneut versuchen", "Abbrechen", "Ohne Speichern beenden");
            if (choice == 2) { break; }
            if (choice != 0) { return false; }
        }

        Ending = true;
        Develop.EndLog($"SaveEnd: Freeze-Schleife über {allTables.Count} Tabelle(n)");

        var idx = 0;
        foreach (var thisTable in allTables) {
            idx++;
            try {
                if (lastForm is FormWithStatusBar fws && !string.IsNullOrEmpty(thisTable.Caption)) {
                    fws.UpdateStatus(ErrorType.Info, ImageCode.Tabelle, $"Entlade '{thisTable.Caption}'...", true);
                }
            } catch { }

            Develop.EndLog($"SaveEnd: [{idx}/{allTables.Count}] Vor UnMasterMe '{thisTable.KeyName}'");
            thisTable.UnMasterMe();
            Develop.EndLog($"SaveEnd: [{idx}/{allTables.Count}] Nach UnMasterMe '{thisTable.KeyName}'");

            Develop.EndLog($"SaveEnd: [{idx}/{allTables.Count}] Vor Freeze '{thisTable.KeyName}'");
            thisTable.Freeze("Beenden...");
            Develop.EndLog($"SaveEnd: [{idx}/{allTables.Count}] Nach Freeze '{thisTable.KeyName}'");
        }

        Develop.EndLog("SaveEnd: Vor ConnectedFormula.DisposeAll()");
        ConnectedFormula.DisposeAll();

        Develop.EndLog("SaveEnd: === ENDE ===");
        return true;
    }

    public static FormManager Starter(Type startform, Type? lastWindow) {
        if (_current is not null) { throw Develop.DebugError("Doppelter Start"); }

        var tmp = new FormManager(); // temporär! Weil ansonsten startet true gilt und bei initialisieren der Fenster unerwartete Effekte auftreten können
        FormBeforeEnd = lastWindow;
        Running = true;
        tmp._lastStartForm = CreateForm(startform, tmp);
        _current = tmp;
        return _current;
    }

    private static Form? CreateForm(Type? frm, FormManager? fm) {
        if (fm is null || frm is null) { return null; }

        var f = Activator.CreateInstance(frm);

        if (f is Form fr) {
            ((System.Windows.Forms.Form)fr).Show();
            fr.BringToFront();

            fm.RegisterFormInternal(fr);
            return fr;
        }

        return null;
    }

    /// <summary>
    /// When each form closes, close the application if no other open forms
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void OnFormClosed(object? sender, System.EventArgs e) {
        lock (FormsLocker) {
            if (Forms.Count > 0) { return; }
        }

        Develop.TraceLogging_End();

        ExitThread();
        Develop.AbortExe(true);
    }

    /// <summary>
    /// Beendet die Anwendung nach dem Schließen des letzten Fensters.
    /// </summary>
    private void OnFormClosing(object? sender, System.Windows.Forms.FormClosingEventArgs e) {
        if (e.Cancel || sender is not Form thisForm) { return; }

        bool last;
        lock (FormsLocker) {
            Forms = [.. Forms.Except([thisForm])];
            last = Forms.Count == 0;
        }

        if (last) {
            // Nur der Haupt-Thread behält nach dem Schließen seine Nachrichtenschleife.
            if (Thread.CurrentThread.ManagedThreadId == _mainThreadId && sender != _lastStartForm && OpenLastMenu() is { } lsf) {
                _lastStartForm = lsf;
            } else {
                thisForm.Enabled = false;
                thisForm.Refresh();
                if (!SaveEnd(thisForm)) {
                    e.Cancel = true;
                    lock (FormsLocker) { Forms = [.. Forms, thisForm]; }
                    thisForm.Enabled = true;
                    return;
                }
            }
        }

        FormRemoved?.Invoke(null, new EventArgs.FormEventArgs(thisForm));
    }

    private void RegisterFormInternal(Form frm) {
        lock (FormsLocker) {
            if (Forms.Contains(frm)) { return; }

            frm.FormClosing += OnFormClosing;
            frm.FormClosed += OnFormClosed;
            Forms = [.. Forms, frm];
        }

        FormAdded?.Invoke(null, new EventArgs.FormEventArgs(frm));
    }

    /// <summary>
    /// Erzeugt das Formular im eigenen Thread, registriert es und pumpt seine
    /// Message-Loop bis zum Schließen des Fensters.
    /// </summary>
    private static void OwnThreadLoop(object? state) {
        if (state is not (MethodInfo starter, ManualResetEventSlim ready)) { return; }

        try {
            if (starter.Invoke(null, null) is Form frm) {
                RegisterForm(frm);
                ready.Set();
                System.Windows.Forms.Application.Run(frm);
            }
        } catch (Exception ex) {
            Develop.DebugPrint("Fenster-Thread abgebrochen: " + ex.Message);
        } finally {
            ready.Set();
        }
    }

    #endregion
}