// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Forms;

/// <summary>
/// Kleines Tool-Fenster, das den Maus-Jiggler anzeigt und aktiv hält; standardmäßig immer im Vordergrund und mit Maus-Icon.
/// </summary>
public sealed partial class MouseJigglerForm : FormWithStatusBar {

    #region Fields

    private readonly MouseJiggler _jiggler = new();

    #endregion

    #region Constructors

    public MouseJigglerForm() : base() {
        InitializeComponent();

        // Das Fenster ist der Schalter: Öffnen schaltet ein, Schließen beendet.
        _jiggler.Start();
    }

    #endregion

    #region Methods

    [StandaloneInfo("Maus-Jiggler", ImageCode.Mauspfeil, "Allgemein", "Bewegt die Maus eine Minute nach der letzten Eingabe um ein Pixel, damit der Rechner nicht in den Idle-Modus geht", 900)]
    public static System.Windows.Forms.Form Start() => new MouseJigglerForm();

    protected override void OnClosed(System.EventArgs e) {
        base.OnClosed(e);
        _jiggler.Dispose();
    }

    #endregion
}
