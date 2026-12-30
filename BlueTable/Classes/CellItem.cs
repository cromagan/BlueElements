// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Classes;

/// <summary>
/// Diese Klasse enthält nur das Aussehen und gibt keinerlei Fachevents ab;
/// FragmentChanged dient ausschließlich dem Bubbling des binären Fragment-Formats.
/// </summary>
public class CellItem : IFragmentStoreable {

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Zelle im binären Fragment-Format. Nur der Zelle selbst bekannt.
    /// </summary>
    public enum CellFragmentType : byte {

        /// <summary>
        /// Zellinhalt als UTF-8-Text.
        /// </summary>
        CellValue = 1,
    }

    #endregion

    #region Constructors

    public CellItem(string value) => Value = value;

    public CellItem() { }

    #endregion

    #region Properties


    internal ColumnItem? Column { get; init; }

    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// Setzt den Wert und meldet die Änderung als Fragment-Event; der Änderungs-Kommentar
    /// geht in den Meta-Stempel des Undo-Eintrags ein. Mit ChangeFlags.None bleibt die
    /// Meldung aus (Nur-Speicher-Schreibzugriff).
    /// </summary>
    public void SetValue(string value, string comment, ChangeFlags reason) {
        if (Value == value) { return; }
        Value = value;

        if (!reason.HasFlag(ChangeFlags.UserCommand)) { return; }

        // FragmentChanged dient ausschließlich dem Bubbling des binären
        // Fragment-Formats; die Zelle hat keine Sub-Items, die Kette bleibt beim Blatt.
        OnFragmentChanged(new FragmentChangedEventArgs(this, CellFragmentType.CellValue, value, comment));
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Eine Zelle hat keine Sub-Items.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (Value is not { Length: > 0 }) { return true; }

        return FragmentRecord.Append(stream, depth, CellFragmentType.CellValue, Value);
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte
    /// Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((CellFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Verarbeitet den Zell-Block; der Inhalt ist das Blatt UTF8Value_withoutSizeData.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((CellFragmentType)record.LeafType) {
            case CellFragmentType.CellValue:
                Value = record.StringContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt den Zellinhalt; benutzerinitiierte Aufrufer melden über SetValue mit ChangeFlags.UserCommand.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (source is not CellItem sourceCell) { return "Quelltyp ungültig"; }

        Value = sourceCell.Value;
        return string.Empty;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged); während einer Unterdrückung ist die Methode eine No-Op.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (EventSuppressor.IsSuppressed) { return; }
        FragmentChanged?.Invoke(this, e);
    }

    #endregion
}
