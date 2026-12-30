// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Enums;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace BlueControls.Controls;

public partial class EasyText {
    // Vom Windows Forms-Designer verwaltete Komponenten.
    private IContainer components; // TODO: Unused
    private TextBox txbText;

    // Die Initialisierung des Textfelds erfolgt im Windows Forms-Designer.
    [DebuggerStepThrough()]
    private void InitializeComponent() {
        txbText = new TextBox();
        SuspendLayout();

        // txbText
        txbText.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        txbText.Cursor = Cursors.IBeam;
        txbText.Location = new Point(1, 1);
        txbText.Name = "txbText";
        txbText.Size = new Size(470, 406);
        txbText.TabIndex = 2;
        txbText.TextChanged += TxbText_TextChanged;

        // EasyText
        Controls.Add(txbText);
        Name = "EasyText";
        Size = new Size(472, 408);
        ResumeLayout(false);
    }

    private void InitializeEditPanel() {
        EditPanelFrame = new GroupBox();
        btnCopy = new Button();
        btnPaste = new Button();
        EditPanelFrame.SuspendLayout();

        // EditPanelFrame
        EditPanelFrame.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        EditPanelFrame.BackColor = Color.FromArgb(244, 245, 246);
        EditPanelFrame.CausesValidation = false;
        EditPanelFrame.Controls.Add(btnPaste);
        EditPanelFrame.Controls.Add(btnCopy);
        EditPanelFrame.GroupBoxStyle = GroupBoxStyle.RoundRect;
        EditPanelFrame.Location = new Point(0, 0);
        EditPanelFrame.Name = "EditPanelFrame";
        EditPanelFrame.Size = new Size(Width, 40);
        EditPanelFrame.TabIndex = 0;
        EditPanelFrame.TabStop = false;
        EditPanelFrame.Visible = false;

        // btnCopy
        btnCopy.ImageCode = "Kopieren|28";
        btnCopy.Location = new Point(0, 2);
        btnCopy.Name = "btnCopy";
        btnCopy.QuickInfo = "Den gesamten Inhalt in die<br>Zwischenablage kopieren.";
        btnCopy.Size = new Size(38, 38);
        btnCopy.TabIndex = 0;
        btnCopy.Click += BtnCopy_Click;

        // btnPaste
        btnPaste.ImageCode = "Clipboard|28";
        btnPaste.Location = new Point(40, 2);
        btnPaste.Name = "btnPaste";
        btnPaste.QuickInfo = "Den Inhalt der Zwischenablage einfügen<br>und den bisherigen Text ersetzen.";
        btnPaste.Size = new Size(38, 38);
        btnPaste.TabIndex = 1;
        btnPaste.Click += BtnPaste_Click;
        EditPanelFrame.ResumeLayout(false);

        // Die Leiste muss über dem Textfeld liegen.
        Controls.Add(EditPanelFrame);
        EditPanelFrame.BringToFront();
    }
}
