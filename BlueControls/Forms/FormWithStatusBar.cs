// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.Windows.Forms;

namespace BlueControls.Forms;

public partial class FormWithStatusBar : Form {

    #region Fields

    /// <summary>
    /// FormManager kennt manche Forms gar nicht, z.b. Splash Screen. Deswegen eigene Collection
    /// </summary>
    private static readonly List<FormWithStatusBar> _formsWithStatusBar = [];

    // Die erste Form registriert den Handler, die letzte meldet ihn ab.
    private static readonly object _handlerLock = new();

    private System.Windows.Forms.Timer? _timMessageClearer;
    private string _lastStatusMessage = string.Empty;

    /// <summary>
    /// Kennzeichnung in <see cref="_lastStatusMessage"/>, wenn die Statusleiste auf „nix zu berichten" steht.
    /// </summary>
    private const string ClearStatusKey = "Nix besonderes zu berichten...";

    #endregion

    #region Constructors

    public FormWithStatusBar() : base() => InitializeComponent();

    #endregion

    #region Properties

    [DefaultValue(66)]
    public int GlobalMenuHeight { get; set; } = 66;

    [DefaultValue(true)]
    public bool MessageBoxOnError { get; set; } = true;

    [DefaultValue(10)]
    public int MessageSeconds { get; } = 10;

    [DefaultValue(true)]
    public bool ShowStatusBar { get; set; } = true;

    #endregion

    #region Methods

    /// <summary>
    /// Statischer Handler der an alle FormWithStatusBar-Instanzen weiterleitet
    /// </summary>
    public static void UpdateStatusBar(ErrorType type, object? reference, ImageCode symbol, string message) {
        if (type == ErrorType.DevelopInfo) { return; }
        FormWithStatusBar[] l;
        lock (_handlerLock) { l = _formsWithStatusBar.ToArray(); }

        var did = false;

        foreach (var thisf in l) {
            if (thisf is { Visible: true, IsDisposed: false }) {
                try {
                    var x = thisf.UpdateStatus(type, symbol, message, did);
                    if (x) { did = true; }
                } catch { }
            }
        }
    }

    /// <summary>
    /// Aktualisiert die Statusleiste dieser Form-Instanz
    /// </summary>
    public bool UpdateStatus(ErrorType type, ImageCode symbol, string message, bool didAlreadyMessagebox) {
        try {
            if (IsDisposed || Disposing || !IsHandleCreated) { return false; }
            if (!ShowStatusBar && !MessageBoxOnError) { return false; }
            if (DesignMode) { return false; }

            if (type == ErrorType.DevelopInfo) { return false; }

            if (InvokeRequired) {
                BeginInvoke(new Func<ErrorType, ImageCode, string, bool, bool>(UpdateStatus), type, symbol, message, didAlreadyMessagebox);
                return true;
            }

            if (capStatusBar.InvokeRequired) { return false; }

            if (_timMessageClearer is null) {
                _timMessageClearer = new System.Windows.Forms.Timer { Interval = MessageSeconds * 1000 };
                _timMessageClearer.Tick += TimMessageClearer_Tick;
            }
            _timMessageClearer.Stop();
            _timMessageClearer.Start();

            //var imagecode = ImageCode.Information;

            if (string.IsNullOrEmpty(message)) {
                if (!ShowStatusBar) { return false; }
                if (_lastStatusMessage.Length > 0) {
                    _lastStatusMessage = string.Empty;
                    capStatusBar.Text = string.Empty;
                    capStatusBar.Refresh();
                }
                return false;
            }

            message = message.Replace("\r\n", "; ");
            message = message.Replace("\r", "; ");
            message = message.Replace("\n", "; ");
            message = message.Replace("<br>", "; ", StringComparison.OrdinalIgnoreCase);
            message = message.Replace("; ; ", "; ");
            message = message.TrimEnd("; ");

            //if (type == ErrorType.Warning) { imagecode = ImageCode.Warnung; }
            //if (type == ErrorType.Error) { imagecode = ImageCode.Kritisch; }

            if (type is ErrorType.Info || !MessageBoxOnError || didAlreadyMessagebox) {
                if (!ShowStatusBar) { return false; }

                // Nur neue Meldungen dürfen über den Zeitstempel eine weitere Zeichnung auslösen.
                var key = type + ";" + message;
                if (key != _lastStatusMessage) {
                    _lastStatusMessage = key;
                    capStatusBar.Text = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + QuickImage.Get(symbol, 16).HTMLCode + " " + message;
                    capStatusBar.Refresh();
                }
                return false;
            }

            if (MessageBoxOnError) {
                Develop.DebugPrint(message);

                if (type == ErrorType.Error) {
                    Notification.Show(message, symbol);
                    //MessageBox.Show(message, imagecode, "Ok");
                    return true;
                }
            }

            return false;
        } catch {
            return false;
        }
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        base.OnHandleCreated(e);
        if (IsDisposed || Disposing || !IsHandleCreated || DesignMode) { return; }

        lock (_handlerLock) {
            if (_formsWithStatusBar.Count == 0) { Develop.MessageDG += UpdateStatusBar; }
            _formsWithStatusBar.AddIfNotExists(this);
        }
    }

    protected override void OnHandleDestroyed(System.EventArgs e) {
        lock (_handlerLock) {
            if (_formsWithStatusBar.Remove(this) && _formsWithStatusBar.Count == 0) { Develop.MessageDG -= UpdateStatusBar; }
        }
        _timMessageClearer?.Dispose();
        _timMessageClearer = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnShown(System.EventArgs e) {
        base.OnShown(e);

        if (btnNeuerModus is null) {
            // Null Abfrage wegen dem Designer
            return;
        }

        capStatusBar.Visible = ShowStatusBar;

        if (Height < 5) {
            btnNeuerModus.Visible = false;
            return;
        }

        if (GlobalMenuHeight > 40) {
            btnNeuerModus.SetBounds(Width - 50 - (Skin.Padding * 2), 24, 50, GlobalMenuHeight);
            btnNeuerModus.Visible = true;
            btnNeuerModus.ButtonStyle = ButtonStyle.Button_Big;
        } else {
            btnNeuerModus.SetBounds(Width - GlobalMenuHeight - (Skin.Padding * 2), 0, GlobalMenuHeight, GlobalMenuHeight);
            btnNeuerModus.Visible = true;
            btnNeuerModus.ButtonStyle = ButtonStyle.Button;
            btnNeuerModus.QuickInfo = "Neuen Modus öffnen";
            btnNeuerModus.Text = string.Empty;
        }

        btnNeuerModus.BringToFront();
    }

    private void btnNeuerModus_Click(object sender, System.EventArgs e) => FormManager.OpenLastMenu();

    private void TimMessageClearer_Tick(object? sender, System.EventArgs e) {
        if (sender != _timMessageClearer) { return; }
        _timMessageClearer?.Stop();
        if (Ending || IsDisposed || Disposing || _lastStatusMessage == ClearStatusKey) { return; }
        _lastStatusMessage = ClearStatusKey;
        capStatusBar.Text = QuickImage.Get(ImageCode.Häkchen, 16).HTMLCode + " Nix besonderes zu berichten...";
    }

    #endregion
}