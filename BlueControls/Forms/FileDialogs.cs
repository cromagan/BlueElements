// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Forms;

public static class FileDialogs {

    #region Methods

    //#region FileDialogs
    //public static void DeleteDir(string Pfad, bool Meldungen = true)
    //{
    //    int ButtonNumber = 0;
    //    Pfad = Pfad.CheckPath();
    //    if (!DirectoryExists(Pfad)) { return; }
    //    if (Meldungen)
    //    {
    //        ButtonNumber = BlueControls.Forms.MessageBox.Show("Soll der Ordner \"" + Pfad + "\"<br>und dessen Inhalt wirklich <b>gelöscht</b> werden?\"", ImageCode.Warnung, "Ja - löschen", "Nein - abbrechen");
    //    }
    //    else
    //    {
    //        ButtonNumber = 0;
    //    }
    //    if (ButtonNumber == 0)
    //    {
    //        try
    //        {
    //            Directory.Delete(Pfad, true);
    //        }
    //        catch (Exception ex)
    //        {
    //            if (Meldungen)
    //            {
    //                BlueControls.Forms.MessageBox.Show("Ordner konnte <b>nicht</b> gelöscht werden:<br>" + ex.Message, ImageCode.Kritisch, "OK");
    //            }
    //            Develop.DebugPrint("Ordner " + Pfad + " konnte nicht gelöscht werden.<br>" + ex.Message);
    //        }
    //    }
    //    else
    //    {
    //        if (Meldungen)
    //        {
    //            BlueControls.Forms.MessageBox.Show("Ordner <b>nicht</b> gelöscht!", ImageCode.Information, "OK");
    //        }
    //    }
    //}

    internal static string? ChooseFile(string title, string filter) {
        using var dialog = new System.Windows.Forms.OpenFileDialog {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true
        };
        return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.FileName : null;
    }

    /// <summary>
    /// Löscht die ausgewählten Dateien auf Wunsch nach Rückfrage.
    /// </summary>
    public static bool DeleteFile(List<string> filelist, bool meldungen) {
        var buttonNumber = 0;
        for (var z = 0; z < filelist.Count; z++) {
            if (!FileExists(filelist[z])) { filelist[z] = string.Empty; }
        }
        filelist = filelist.SortedDistinctList();
        if (filelist.Count == 0) { return false; }
        if (meldungen) {
            buttonNumber = filelist.Count == 1
                ? MessageBox.Show("Soll die Datei<br>\"" + filelist[0] + "\"<br>wirklich <b>gelöscht</b> werden?\"", ImageCode.Warnung, "Ja - löschen", "Nein - abbrechen")
                : MessageBox.Show("Sollen wirklich " + filelist.Count + " Dateien<br><b>gelöscht</b> werden?\"", ImageCode.Warnung, "Ja - löschen", "Nein - abbrechen");
        }
        return buttonNumber == 0 && IO.DeleteFile(filelist);
    }

    /// <summary>
    /// Löscht die Datei auf Wunsch nach Rückfrage.
    /// </summary>
    public static bool DeleteFile(string file, bool rückfrage) {
        List<string> f =
        [
            file
        ];
        return DeleteFile(f, rückfrage);
    }

    #endregion
}
