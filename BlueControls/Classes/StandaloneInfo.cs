// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Classes;

public class StandaloneInfo : Attribute {

    #region Constructors

    public StandaloneInfo(string name, ImageCode symbol, string kategorie, string quickInfo, int sort) {
        Name = name;
        Image = QuickImage.Get(symbol, 48);
        Kategorie = kategorie;
        Sort = sort;
        QuickInfo = quickInfo;
    }

    public StandaloneInfo(string name, QuickImage image, string kategorie, string quickInfo, int sort) {
        Name = name;
        Image = image;
        Kategorie = kategorie;
        Sort = sort;
        QuickInfo = quickInfo;
    }

    public StandaloneInfo(string name, string image, string kategorie, string quickInfo, int sort) {
        Name = name;
        Image = QuickImage.Get(image);
        Kategorie = kategorie;
        Sort = sort;
        QuickInfo = quickInfo;
    }

    #endregion

    #region Properties

    /// <summary>
    /// True: Der Start erfolgt über FormManager.OpenInOwnThread im eigenen UI-Thread
    /// mit eigener Message-Loop. Wird per benanntem Argument gesetzt.
    /// </summary>
    public bool EigenerThread { get; set; }

    public QuickImage Image { get; }
    public string Kategorie { get; }
    public string Name { get; }
    public string QuickInfo { get; }
    public int Sort { get; }

    #endregion
}