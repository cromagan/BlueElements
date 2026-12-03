// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;

namespace BlueControls;

public partial class Befehlsreferenz : Form {

    #region Constructors

    public Befehlsreferenz() {
        InitializeComponent();
        WriteCommandsToList();
    }

    #endregion

    #region Methods

    private static void GetUses(ScriptCommand thisc, int max) {
        if (thisc.UsesInDB.Count >= max) { return; }

        foreach (var thisTb in Table.AllInstances()) {
            if (!thisTb.IsDisposed && thisTb is TableFileNew) {
                if (thisTb.EventScript.ToString(false).IndexOfWord(thisc.KeyName, 0, System.Text.RegularExpressions.RegexOptions.IgnoreCase) >= 0) {
                    thisc.UsesInDB.AddIfNotExists("Tabelle: " + thisTb.Caption);
                    if (thisc.UsesInDB.Count >= max) { return; }
                }
            }
        }
    }

    private void btnFilterDel_Click(object sender, System.EventArgs e) => txbFilter.Text = string.Empty;

    private void btnVerwendung_Click(object sender, System.EventArgs e) => ScriptVerwendung.Show();

    private void lstCommands_ItemClicked(object sender, ListItemEventArgs e) {
        var co = string.Empty;
        if (e.Item is ReadableListItem { Item: ScriptCommand thisc }) {
            GetUses(thisc, 5);

            co += thisc.HintText(true);
        }
        txbComms.Text = co;
    }

    private void txbFilter_TextChanged(object sender, System.EventArgs e) {
        lstCommands.FilterText = txbFilter.Text;
        btnFilterDel.Enabled = Enabled && !string.IsNullOrEmpty(txbFilter.Text);
    }

    private void WriteCommandsToList() {
        lstCommands.ItemClear();

        foreach (var thisc in ScriptCommand.AllMethods.Instances) {
            lstCommands.ItemAdd(ItemOf(thisc));
        }
    }

    #endregion
}