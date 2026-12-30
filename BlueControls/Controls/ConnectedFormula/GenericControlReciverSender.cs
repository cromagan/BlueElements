// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.FunktionsItems_Formular.Abstract;

namespace BlueControls.Controls.ConnectedFormula;

public class GenericControlReciverSender : GenericControlReciver {

    #region Fields

    private const int MaxRecursionDepth = 10;
    private int _recursionDepth;

    #endregion

    #region Constructors

    public GenericControlReciverSender(bool doubleBuffer, bool useBackgroundBitmap, bool mouseHighlight) : base(doubleBuffer, useBackgroundBitmap, mouseHighlight) {
        FilterOutput = new($"{_outputf} {GetType().Name}");
        FilterOutput.FilterChanged += FilterOutput_FilterChanged;
        FilterOutput.Disposed += FilterOutput_Disposed;
    }

    #endregion

    #region Events

    public event EventHandler? FilterOutputPropertyChanged;

    #endregion

    #region Properties

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<GenericControlReciver> Childs { get; } = [];

    /// <summary>
    /// Der Ausgangsfilter dieses Controls. Wird an alle Child-Controls als Teil
    /// deren FilterInput weitergegeben. Änderungen lösen automatisch
    /// Invalidate_FilterInput() bei allen Childs aus.
    /// </summary>
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FilterCollection FilterOutput { get; }

    #endregion

    #region Methods

    public void DoDefaultSettings(ConnectedFormulaView? parentFormula, ReciverSenderPadItem source, string mode) {
        FilterOutput.Table = source.TableOutput;
        base.DoDefaultSettings(parentFormula, source, mode);
    }

    internal void ChildIsBorn(GenericControlReciver child) {
        if (child.IsDisposed || IsDisposed) { return; }

        child.Parents.AddIfNotExists(this);

        Childs.AddIfNotExists(child);

        BeginUpdate();
        try {
            child.Invalidate_FilterInput();
        } finally {
            EndUpdate();
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            Parent?.Controls.Remove(this);

            foreach (var thisChild in Childs) {
                thisChild.Parents.Remove(this);
            }

            Childs.Clear();
            FilterOutput.Dispose();
        }

        base.Dispose(disposing);
    }

    protected void Invalidate_FilterOutput() => FilterOutput.Clear();

    private void FilterOutput_Disposed(object? sender, System.EventArgs e) {
        if (IsDisposed) { return; }

        FilterOutput.FilterChanged -= FilterOutput_FilterChanged;
        FilterOutput.Disposed -= FilterOutput_Disposed;
        FilterOutput.Table = null;
    }

    private void FilterOutput_FilterChanged(object? sender, System.EventArgs e) {
        if (IsDisposed || Disposing || FilterOutput.IsDisposed) { return; }
        if (InvokeRequired) {
            try {
                BeginInvoke(new EventHandler(FilterOutput_FilterChanged), sender, e);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        if (_recursionDepth >= MaxRecursionDepth) {
            Develop.DebugError("Maximale Rekursionstiefe erreicht");
            return;
        }

        _recursionDepth++;
        try {
            var childSnapshot = Childs.ToArray();

            BeginUpdate();
            try {
                foreach (var thisChild in childSnapshot) {
                    if (!thisChild.IsDisposed) {
                        thisChild.Invalidate_FilterInput();
                        thisChild.Invalidate();
                    }
                }
            } finally {
                EndUpdate();
            }

            OnFilterOutputPropertyChanged();
        } catch (Exception ex) {
            Develop.DebugError("Fehler in FilterOutput_FilterChanged: " + ex.Message);
        } finally {
            _recursionDepth--;
        }
    }

    protected virtual void OnFilterOutputPropertyChanged() {
        if (IsDisposed || Disposing) { return; }
        FilterOutputPropertyChanged?.Invoke(this, System.EventArgs.Empty);
    }

    #endregion
}
