// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.Interfaces;

public interface IHasScript {

    #region Methods

    /// <summary>
    /// Liefert Name (KeyName) und Text aller Skripte dieses Objekts.
    /// Die Beschreibungen sind live: Änderungen an Script schreiben direkt zurück.
    /// </summary>
    IEnumerable<ScriptDescription> GetAllScripts();

    #endregion
}

public static class IHasScriptExtension {

    #region Methods

    /// <summary>
    /// Ersetzt in allen Skripten dieses Objekts den Suchtext und liefert die Anzahl geänderter Skripte.
    /// </summary>
    public static int ReplaceInScripts(this IHasScript hasScript, string suchText, string ersetzText) {
        var count = 0;

        foreach (var sd in hasScript.GetAllScripts()) {
            if (sd.Script is not { Length: > 0 } s) { continue; }

            var newScript = s.Replace(suchText, ersetzText);
            if (newScript == s) { continue; }

            sd.Script = newScript;
            count++;
        }

        return count;
    }

    #endregion
}