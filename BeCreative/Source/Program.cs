// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.ClassesStatic;
using BlueControls.Classes;
using System.Diagnostics;
using System.Windows.Forms;

namespace BeCreative {

    internal static class Program {

        #region Methods

        /// <summary>
        /// Der Haupteinstiegspunkt für die Anwendung.
        /// </summary>
        [STAThread]
        private static void Main() {
            // DPI-Awareness MUSS vor allen anderen Application-Aufrufen stehen
            Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!Debugger.IsAttached && Array.IndexOf(Environment.GetCommandLineArgs(), "--attach") >= 0) {
                Debugger.Launch();
            }

            Develop.StartService();
            UserGroup = Administrator;
            Application.Run(FormManager.Starter(typeof(BlueControls.Forms.Start), typeof(BlueControls.Forms.Start)));
            //Application.Run(new Start());
            //BlueBasics.Develop.TraceLogging_End();
        }

        #endregion
    }
}