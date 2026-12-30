// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using System.Diagnostics.CodeAnalysis;
using System.Windows.Forms;

namespace BlueControls.Controls;

internal partial class ConnectedFormulaScriptButton : GenericControlReciver {

    #region Constructors

    public ConnectedFormulaScriptButton() : base(false, false, false) => InitializeComponent();

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonArgs Drückbar_wenn { get; init; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ImageCode {
        get => mainButton.ImageCode;
        init => mainButton.ImageCode = value;
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Script { get; init; } = string.Empty;

    [AllowNull]
    public override string Text {
        get => mainButton.Text;
        set => mainButton.Text = value;
    }

    #endregion

    #region Methods

    protected override void HandleChangesNow() {
        if (IsDisposed || Disposing) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        base.HandleChangesNow();
        RowsInputChangedHandled = true;

        if (string.IsNullOrEmpty(Script)) {
            Enabled = false;
            return;
        }
        if (Drückbar_wenn == ButtonArgs.Egal) {
            Enabled = true;
            return;
        }
        if (FilterInput is not { IsDisposed: false } input || input.EnsureRowsCalculated(false, out var rows).IsFailed) {
            Enabled = false;
            return;
        }

        switch (Drückbar_wenn) {
            case ButtonArgs.Keine_Zeile:
                Enabled = rows.Count == 0;
                break;
            case ButtonArgs.Genau_eine_Zeile:
                Enabled = rows.Count == 1;
                break;
            case ButtonArgs.Eine_oder_mehr_Zeilen:
                Enabled = rows.Count > 0;
                break;
            default:
                Enabled = false;
                break;
        }
    }

    private void mainButton_MouseUp(object sender, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || IsDisposed || Disposing || !mainButton.Enabled || Parent is not { } parent) { return; }

        mainButton.Enabled = false;
        try {
            var view = parent as ConnectedFormulaView;
            var page = view?.Page;
            var entry = view?.ShowingRow;
            if (IsDisposed || Disposing || Parent != parent || view?.Page != page) { return; }
            mainButton.Refresh();
            HandleChangesNow();
            if (!Enabled || IsDisposed || Disposing || Parent != parent || !FilterInputChangedHandled || !RowsInputChangedHandled) { return; }

            #region Zutaten für ExecuteScript sammeln

            // Nur bei genau einer erforderlichen Zeile die Eingangszeile übergeben.
            var row = Drückbar_wenn == ButtonArgs.Genau_eine_Zeile ? RowSingleOrNull() : null;
            if (Drückbar_wenn == ButtonArgs.Genau_eine_Zeile && row is null) { return; }
            var filter = FilterInput;
            var tb = row?.Table ?? filter?.Table;
            if (tb is { IsDisposed: true } || filter is { IsDisposed: true }) { return; }
            var mode = Mode;
            var fieldSources = IHasFieldVariableExtension.GetFieldSources(this);
            var fieldValues = IHasFieldVariableExtension.GetFieldStartValues(fieldSources);
            var startValues = row?.CellStartValues() ?? [];

            #endregion

            var t = ScriptButtonPadItem.ExecuteScript(Script, mode, true, row, tb, filter, fieldSources);
            var errorreason = string.Empty;

            if (t.Failed) {
                errorreason = t.ProtocolText is { Length: > 0 } protocol ? protocol : t.FailedReason;
            } else if (IsDisposed || Disposing || Parent != parent || Mode != mode || view?.Page != page || view?.ShowingRow != entry || !FilterInputChangedHandled ||
                       filter != FilterInput || filter is { IsDisposed: true } || tb is { IsDisposed: true }) {
                errorreason = "Das Formular wurde während des Skriptes geändert.";
            } else if (row is not null && (row.IsDisposed || row != filter?.RowSingleOrNull || row.FirstChangedCell(startValues) is not null)) {
                errorreason = "Die Zeile wurde während des Ausführens verändert.";
            } else if (t.Variables is { } vars) {
                #region Variablen zurückschreiben

                errorreason = IHasFieldVariableExtension.WriteBackFieldSources(fieldValues, vars, parent, false);
                if (errorreason.Length == 0 && tb is not null) {
                    errorreason = tb.WriteBackVariables(row, vars, false, null, "Script-Button-Press", true, startValues);
                }
                if (errorreason.Length == 0) {
                    errorreason = IHasFieldVariableExtension.WriteBackFieldSources(fieldValues, vars, parent, true);
                }

                #endregion
            } else {
                errorreason = "Keine Skriptvariablen verfügbar.";
            }

            if (errorreason.Length > 0) {
                Develop.Message(ErrorType.DevelopInfo, null, BlueBasics.Enums.ImageCode.Kritisch, $"Fehler: {errorreason}");
                Forms.MessageBox.Show($"Dieser Knopfdruck wurde nicht komplett ausgeführt.\r\n\r\nGrund:\r\n{errorreason}", BlueBasics.Enums.ImageCode.Kritisch, "Ok");
            }
        } finally {
            if (!IsDisposed && !Disposing && !mainButton.IsDisposed) {
                mainButton.Enabled = true;
                mainButton.Refresh();
            }
        }
    }

    #endregion
}
