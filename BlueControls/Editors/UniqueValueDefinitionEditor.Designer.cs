// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Enums;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ListBox = BlueControls.Controls.ListBox;
using TextBox = BlueControls.Controls.TextBox;

namespace BlueControls.Forms {
    public partial class UniqueValueDefinitionEditor {
        [DebuggerStepThrough()]
        private void InitializeComponent() {
            lbxKeyColumns = new ListBox();
            capKeyColumns = new Caption();
            txbFilter = new TextBox();
            SuspendLayout();
            //
            // lbxKeyColumns
            //
            lbxKeyColumns.AddAllowed = AddType.None;
            lbxKeyColumns.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lbxKeyColumns.Appearance = ListBoxAppearance.Listbox_Boxes;
            lbxKeyColumns.AutoSort = true;
            lbxKeyColumns.CheckBehavior = CheckBehavior.MultiSelection;
            lbxKeyColumns.FilterText = null;
            lbxKeyColumns.Location = new Point(0, 48);
            lbxKeyColumns.Name = "lbxKeyColumns";
            lbxKeyColumns.Size = new Size(352, 344);
            lbxKeyColumns.TabIndex = 8;
            lbxKeyColumns.ItemCheckedChanged += lbxKeyColumns_ItemCheckedChanged;
            //
            // capKeyColumns
            //
            capKeyColumns.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capKeyColumns.CausesValidation = false;
            capKeyColumns.Location = new Point(0, 0);
            capKeyColumns.Name = "capKeyColumns";
            capKeyColumns.Size = new Size(352, 24);
            capKeyColumns.Text = "<b><u>Einzigartige Spaltenkombination:</b><u>";
            //
            // txbFilter
            //
            txbFilter.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            txbFilter.Location = new Point(0, 24);
            txbFilter.Name = "txbFilter";
            txbFilter.QuickInfo = "Spalten filtern";
            txbFilter.Size = new Size(352, 24);
            txbFilter.TabIndex = 9;
            txbFilter.TextChanged += txbFilter_TextChanged;
            //
            // UniqueValueDefinitionEditor
            //
            AutoScaleMode = AutoScaleMode.None;
            Controls.Add(lbxKeyColumns);
            Controls.Add(capKeyColumns);
            Controls.Add(txbFilter);
            Name = "UniqueValueDefinitionEditor";
            Size = new Size(355, 392);
            ResumeLayout(false);

        }
        private ListBox lbxKeyColumns;
        private Caption capKeyColumns;
        private TextBox txbFilter;
    }
}
