// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Tests;

/// <summary>
/// Roundtrip-Test für Formular-Dateien (.cfo): Die Datei wird neu angelegt, befüllt und in
/// mehreren Phasen gespeichert, verworfen, neu geladen und verglichen — byte-weise über die
/// Snapshot-Stände und inhaltlich über den Seiten-/Item-Fingerabdruck.
/// </summary>
[TestClass]
public class FormulaCfoTests : FormulaRoundtripTestBase {

    #region Properties

    protected override string LayoutName => "Formula_cfo";

    protected override string Suffix => "cfo";

    #endregion
}
