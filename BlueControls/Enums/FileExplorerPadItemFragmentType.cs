// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von FileExplorerPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum FileExplorerPadItemFragmentType : byte {
    Path = 13,
    PathMin = 14,
    Filter = 15,
    CreateDir = 16,
    DeleteEmptyDir = 17
}
