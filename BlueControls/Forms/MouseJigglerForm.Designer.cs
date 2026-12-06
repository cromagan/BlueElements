// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace BlueControls.Forms;

public sealed partial class MouseJigglerForm {
    //Hinweis: Die folgende Prozedur ist für den Windows Form-Designer erforderlich.
    //Das Bearbeiten ist mit dem Windows Form-Designer möglich.
    //Das Bearbeiten mit dem Code-Editor ist nicht möglich.
    [DebuggerStepThrough()]
    private void InitializeComponent() {
        capStatus = new Caption();
        pnlStatusBar.SuspendLayout();
        SuspendLayout();
        // 
        // capStatusBar
        // 
        capStatusBar.Size = new Size(50, 24);
        // 
        // pnlStatusBar
        // 
        pnlStatusBar.Location = new Point(0, 68);
        pnlStatusBar.Size = new Size(50, 24);
        // 
        // capStatus
        // 
        capStatus.CausesValidation = false;
        capStatus.Dock = DockStyle.Fill;
        capStatus.Location = new Point(0, 0);
        capStatus.Name = "capStatus";
        capStatus.Size = new Size(50, 92);
        capStatus.Text = "<ImageCode=MausPfeil|48><br>Mouse<br>Jiggler";
        capStatus.Translate = false;
        // 
        // MouseJigglerForm
        // 
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(50, 92);
        Controls.Add(capStatus);
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        GlobalMenuHeight = 16;
        MaximizeBox = false;
        MinimumSize = new Size(48, 48);
        Name = "MouseJigglerForm";
        ShowInTaskbar = false;
        ShowStatusBar = false;
        Tag = "";
        Text = "Maus-Jiggler";
        TopMost = true;
        Controls.SetChildIndex(capStatus, 0);
        Controls.SetChildIndex(pnlStatusBar, 0);
        pnlStatusBar.ResumeLayout(false);
        ResumeLayout(false);
    }

    private Caption capStatus;
}
