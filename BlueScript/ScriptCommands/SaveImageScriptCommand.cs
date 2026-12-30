// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Drawing.Imaging;
using static BlueBasics.ClassesStatic.IO;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Speichert das Bild auf die Festplatte
/// </summary>
internal class SaveImageScriptCommand : ScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId], [BitmapScriptVariable.ClassId]];
    public override string Command => "saveimage";
    public override List<string> Constants => ["PNG", "JPG", "BMP"];
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "SaveImage(Filename, PNG/JPG/BMP, Bild);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {

        #region  Bild ermitteln (img)

        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) { return new DoItFeedback("Bildexport benötigt Windows.", true); }
        var img = attvar.ValueBitmapGet(2);
        if (img is null) { return new DoItFeedback("Bild fehlerhaft.", true); }

        #endregion

        #region  Dateinamen ermitteln (filn)

        var filn = attvar.ValueStringGet(0);
        var opr = CanCreateFile(filn);
        if (opr.IsFailed) { return new DoItFeedback(opr.FailedReason, true); }

        #endregion

        // Das Bild direkt in die temporäre Datei schreiben.

        ImageFormat format;
        switch (attvar.ValueStringGet(1).ToUpperInvariant()) {
            case "PNG":
                format = ImageFormat.Png;
                break;

            case "BMP":
                format = ImageFormat.Bmp;
                break;

            case "JPG":
            case "JPEG":
                format = ImageFormat.Jpeg;
                break;

            default:
                return new DoItFeedback("Export-Format unbekannt.", true);
        }

        void Save(System.IO.Stream stream) {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) { throw new PlatformNotSupportedException(); }
            img.Save(stream, format);
        }
        var result = WriteNewFile(filn, Save);
        return result.IsFailed ? new DoItFeedback(result.FailedReason, true) : DoItFeedback.Null();
    }

    #endregion
}
