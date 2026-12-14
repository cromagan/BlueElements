// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.TableElements;
using System.Runtime.CompilerServices;

namespace BlueControls.ClassesStatic;

public static class ColumnViewItemRenderingExtensions {

    #region Fields

    /// <summary>
    /// Hält zusätzliche Render-Daten pro ColumnViewCollection vor. Da es sich um eine
    /// ConditionalWeakTable{TKey, TValue} handelt, werden die Einträge automatisch
    /// freigegeben, wenn die zugehörige Collection garbage-collected wird.
    /// </summary>
    private static readonly ConditionalWeakTable<ColumnViewCollection, CollectionRenderingData> _collectionRenderingData = [];

    /// <summary>
    /// Hält zusätzliche Render-Daten pro ColumnViewItem vor (z. B. Position, Breite,
    /// gecachter Renderer). Da es sich um eine ConditionalWeakTable{TKey, TValue}
    /// handelt, werden die Einträge automatisch freigegeben, wenn das zugehörige Item garbage-collected wird.
    /// </summary>
    private static readonly ConditionalWeakTable<ColumnViewItem, RenderingData> _renderingData = [];

    #endregion

    #region Methods

    public static int CanvasContentWidth(this ColumnViewItem cvi, string style) {
        if (cvi.FixedWidth > 0) { return cvi.FixedWidth; }
        if (_renderingData.TryGetValue(cvi, out var data) && data.CanvasContentWidth is { } v) { return v; }

        var renderer = cvi.GetRenderer(style);
        v = CalculateCanvasContentWith(cvi.Column, renderer);
        _renderingData.GetOrCreateValue(cvi).CanvasContentWidth = v;
        return v;
    }

    public static bool CollapsableEnabled(this ColumnViewItem cvi, string style) => cvi.CanvasContentWidth(style) > 40 || !cvi.IsExpanded;

    public static void ComputeAllColumnPositions(this ColumnViewCollection cvc, int tableviewWith, float zoom) {
        var collData = _collectionRenderingData.GetOrCreateValue(cvc);

        // Neu berechnen, wenn explizit invalidiert ODER sich die verfügbare Breite geändert hat.
        // Letzteres passiert z. B., wenn ein Slider eingeblendet wird und die Zeichnenfläche schmaler wird.
        // Ohne diese Prüfung blieben die Spalten nach einem Resize zu breit, bis ein
        // Aus-/Einklappen Invalidated auf true setzt.
        if (!cvc.Invalidated && collData.LastUsedTableViewWidth == tableviewWith) { return; }

        collData.ControlColumnsPermanentWidth = 0;
        collData.ControlColumnsWidth = 0;
        if (cvc.IsDisposed) { return; }

        cvc.Invalidated = false;
        collData.LastUsedTableViewWidth = tableviewWith;
        var maxX = 0;

        foreach (var thisViewItem in cvc.RenderingItems) {
            thisViewItem.ComputeLocation(cvc, maxX, tableviewWith, zoom);

            maxX = thisViewItem.ControlColumnRight(0);

            if (thisViewItem.Permanent) {
                collData.ControlColumnsPermanentWidth = Math.Max(maxX, collData.ControlColumnsPermanentWidth);
            }

            collData.ControlColumnsWidth = Math.Max(maxX, collData.ControlColumnsWidth);
        }

        ScaleToFit(cvc, tableviewWith, collData);
    }

    public static void ComputeLocation(this ColumnViewItem cvi, ColumnViewCollection parent, int x, int tableviewWith, float zoom) {
        GetRenderingData(cvi).ControlColumnLeft = x;

        if (!cvi.IsOk()) {
            // Item ohne gültige Spalte (z. B. während eines Reloads): minimale
            // Breite zuweisen, damit die Positionskette nicht abreißt. Ohne dies
            // übernimmt maxX den Altstand/Default (0 + 16) und alle folgenden
            // Spalten werden gestapelt am Ansichtsanfang positioniert — sie
            // "verschwinden" bis zur nächsten vollständigen Neuberechnung.
            GetRenderingData(cvi).ControlColumnWidth = 16.CanvasToControl(zoom);
            return;
        }

        GetRenderingData(cvi).ControlColumnWidth = ComputeControlColumnWidth(cvi, parent, tableviewWith, zoom);
    }

    public static int ControlColumnLeft(this ColumnViewItem cvi, float offsetX) {
        if (cvi.Permanent) {
            return GetRenderingData(cvi).ControlColumnLeft;
        }

        return GetRenderingData(cvi).ControlColumnLeft + (int)offsetX;
    }

    public static int ControlColumnRight(this ColumnViewItem cvi, float offsetX) => cvi.ControlColumnLeft(offsetX) + cvi.ControlColumnWidth();

    public static int ControlColumnsPermanentWidth(this ColumnViewCollection cvc) => _collectionRenderingData.TryGetValue(cvc, out var d) ? d.ControlColumnsPermanentWidth : 0;

    public static int ControlColumnsWidth(this ColumnViewCollection cvc) => _collectionRenderingData.TryGetValue(cvc, out var d) ? d.ControlColumnsWidth : 0;

    public static int ControlColumnWidth(this ColumnViewItem cvi) => GetRenderingData(cvi).ControlColumnWidth ?? 16;

    public static Renderer.Renderer GetRenderer(this ColumnViewItem cvi, string style) {
        var data = GetRenderingData(cvi);
        var rendererName = cvi.Renderer;
        var rendererSettings = cvi.RendererSettings;

        if (data.Renderer is not null
            && data.RendererName == rendererName
            && data.RendererSettings == rendererSettings) { return data.Renderer; }

        data.RendererName = rendererName;
        data.RendererSettings = rendererSettings;
        data.CanvasContentWidth = null; // Neuer Renderer kann andere Inhaltsbreite liefern
        data.Renderer = TableView.RendererOf(rendererName, rendererSettings, style);
        return data.Renderer;
    }

    public static void Invalidate_CanvasContentWidth(this ColumnViewItem cvi) {
        if (_renderingData.TryGetValue(cvi, out var data)) {
            data.CanvasContentWidth = null;
        }
        cvi.OnLayoutInvalidated();
    }

    internal static int CalculateCanvasContentWith(ColumnItem? column, Renderer.Renderer renderer) {
        if (column is not { IsDisposed: false }) { return 16; }
        if (column.Table is not { IsDisposed: false } tb) { return 16; }
        if (column.FixedColumnWidth > 0) { return column.FixedColumnWidth; }

        try {
            return Math.Max(16, tb.Row
                .Select(row => row.CellGetString(column))
                .Distinct() // Berechnet ContentSize für jeden eindeutigen Text nur EINMAL
                .Select(text => renderer.ContentSize(text, column.DoOpticalTranslation).Width)
                .DefaultIfEmpty(0)
                .Max());
        } catch {
            Develop.AbortAppIfStackOverflow();
            return CalculateCanvasContentWith(column, renderer);
        }
    }

    private static int ComputeControlColumnWidth(ColumnViewItem cvi, ColumnViewCollection? parent, int tableviewWith, float zoom) {
        var p16 = 16.CanvasToControl(zoom);
        var pa = 8.CanvasToControl(zoom);

        if (parent is null) { return p16; }

        if (cvi.FixedWidth > 0) {
            var vw = cvi.FixedWidth.CanvasToControl(zoom);
            GetRenderingData(cvi).ControlColumnWidth = vw;
            return vw;
        }

        if (cvi.Column is not { IsDisposed: false }) {
            GetRenderingData(cvi).ControlColumnWidth = p16;
            return p16;
        }

        var minw = p16 * (cvi.Column.Caption.CountString("\r") + 1) + pa;

        int cw;
        if (!cvi.IsExpanded) {
            cw = minw;
        } else {
            // SheetStyle des Parents verwenden, damit der Renderer mit dem korrekten
            // Style erzeugt wird (solange er noch nicht gecacht ist).
            var sheetStyle = parent?.SheetStyle ?? Win11;
            cw = cvi.Permanent
                ? Math.Min(cvi.CanvasContentWidth(sheetStyle).CanvasToControl(zoom) + pa, (int)(tableviewWith * 0.3))
                : Math.Min(cvi.CanvasContentWidth(sheetStyle).CanvasToControl(zoom) + pa, (int)(tableviewWith * 0.6));
        }

        cw = Math.Max(cw, FilterBarTableElement.AutoFilterSize.CanvasToControl(zoom));
        cw = Math.Max(cw, minw);

        if (parent?.Ansichtbearbeitung ?? false) {
            cw = Math.Max(cw, (EditBarTableElement.ButtonCount * EditBarTableElement.ButtonSize + 8).CanvasToControl(zoom));
        }

        GetRenderingData(cvi).ControlColumnWidth = cw;
        return cw;
    }

    private static RenderingData GetRenderingData(ColumnViewItem cvi) => _renderingData.GetOrCreateValue(cvi);

    private static void ScaleToFit(ColumnViewCollection cvc, int tableviewWith, CollectionRenderingData collData) {
        if (cvc.IsDisposed) { return; }

        var mode = cvc.ScaleToFit;
        if (mode == ScaleToFitMode.Aus) { return; }

        var totalWidth = collData.ControlColumnsWidth;

        if (totalWidth <= 0 || totalWidth == tableviewWith) { return; }

        var isEnlarge = totalWidth < tableviewWith;

        // Minimal: Nur vergrößern möglich
        if (mode == ScaleToFitMode.Minimal && !isEnlarge) { return; }

        int widthThreshold;
        double minScale;
        double maxScale;

        switch (mode) {
            case ScaleToFitMode.Aggressiv:
                widthThreshold = 50;
                minScale = 0.3;
                maxScale = 3.0;
                break;

            case ScaleToFitMode.Maximum:
                widthThreshold = 16;
                minScale = 0.3;
                maxScale = 100.0;
                break;

            default:
                widthThreshold = 150;
                minScale = 0.6;
                maxScale = 2.5;
                break;
        }

        var items = cvc.RenderingItems.ToList();
        var isEligible = new bool[items.Count];

        for (var i = 0; i < items.Count; i++) {
            // Virtuelle Spalten (Pin, Hinzufügen) und die SYS_ROWSORTINDEX-
            // Spalte behalten immer ihre feste Breite und werden nicht skaliert.
            isEligible[i] = items[i].FixedWidth == 0
                && items[i].ControlColumnWidth() > widthThreshold
                && items[i].Column?.KeyName != SystemColumnKeys.RowSortIndex;
        }

        var scaleFactor = 1.0;

        // Iterativ: Spalten, die durch Skalierung unter den widthThreshold rutschen würden,
        // werden von der Skalierung ausgenommen und der Faktor neu berechnet.
        while (true) {
            var eligibleWidth = 0;
            var ineligibleWidth = 0;
            for (var i = 0; i < items.Count; i++) {
                if (isEligible[i]) {
                    eligibleWidth += items[i].ControlColumnWidth();
                } else {
                    ineligibleWidth += items[i].ControlColumnWidth();
                }
            }

            if (eligibleWidth <= 0) { return; }

            var targetWidth = tableviewWith - ineligibleWidth;
            if (targetWidth <= 0) { return; }

            scaleFactor = (double)targetWidth / eligibleWidth;

            if (scaleFactor > maxScale || scaleFactor < minScale) { return; }

            // Nur bei Verkleinerung kann eine Spalte unter den Threshold rutschen
            if (scaleFactor >= 1.0) { break; }

            var moved = false;
            for (var i = 0; i < items.Count; i++) {
                if (isEligible[i] && (int)Math.Round(items[i].ControlColumnWidth() * scaleFactor) < widthThreshold) {
                    isEligible[i] = false;
                    moved = true;
                }
            }

            if (!moved) { break; }
        }

        var newMaxX = 0;
        for (var i = 0; i < items.Count; i++) {
            int newWidth;
            if (isEligible[i]) {
                newWidth = (int)Math.Round(items[i].ControlColumnWidth() * scaleFactor);
            } else {
                newWidth = items[i].ControlColumnWidth();
            }

            GetRenderingData(items[i]).ControlColumnLeft = newMaxX;
            GetRenderingData(items[i]).ControlColumnWidth = newWidth;
            newMaxX += newWidth;
        }

        collData.ControlColumnsWidth = newMaxX;
        collData.ControlColumnsPermanentWidth = 0;
        foreach (var cvi in cvc.RenderingItems) {
            if (cvi.Permanent) {
                collData.ControlColumnsPermanentWidth = Math.Max(cvi.ControlColumnRight(0), collData.ControlColumnsPermanentWidth);
            }
        }
    }

    #endregion
}