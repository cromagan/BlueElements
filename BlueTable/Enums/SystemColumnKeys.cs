// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Enums;

/// <summary>
/// Definiert die bekannten System-Spaltennamen.
/// </summary>
public static class SystemColumnKeys {
    public const string RowState = "SYS_ROWSTATE";
    public const string DateChanged = "SYS_DATECHANGED";
    public const string Changer = "SYS_CHANGER";
    public const string DateCreated = "SYS_DATECREATED";
    public const string Creator = "SYS_CREATOR";
    public const string Correct = "SYS_CORRECT";
    public const string Locked = "SYS_LOCKED";
    public const string RowKey = "SYS_ROWKEY";

    /// <summary>
    /// Kommentar, warum die Zeile erstellt wurde; wird beim Zeilen-Anlegen gesetzt.
    /// </summary>
    public const string CreateComment = "SYS_CREATECOMMENT";

    /// <summary>
    /// Kommentar der letzten Zelländerung; wird bei jeder Zelländerung überschrieben.
    /// </summary>
    public const string ChangeComment = "SYS_CHANGECOMMENT";

    /// <summary>
    /// Benutzerdefinierte Sortierung. Ist diese Spalte vorhanden, wird die
    /// Tabellen-Sortierung fixiert und immer aufsteigend nach diesem Index sortiert.
    /// </summary>
    public const string RowSortIndex = "SYS_ROWSORTINDEX";

    public const string Chapter_Obsolete = "SYS_CHAPTER";

    /// <summary>
    /// Feste Reihenfolge der Systemspalten: AddSystem legt sie so an und
    /// ColumnItem.SaveOrderRank ordnet sie am Ende der Spalten so ein.
    /// </summary>
    public static readonly string[] Order = [
        RowKey,
        RowState,
        DateChanged,
        Changer,
        ChangeComment,
        DateCreated,
        Creator,
        CreateComment,
        Correct,
        Locked
    ];

    // Alte Alternativnamen
    public const string ChangeDate_Alt = "SYS_CHANGEDATE";
    public const string CreateDate_Alt = "SYS_CREATEDATE";
}
