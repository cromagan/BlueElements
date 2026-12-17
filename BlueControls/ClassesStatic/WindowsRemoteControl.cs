// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Structs;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BlueControls.ClassesStatic;

public static class WindowsRemoteControl {

    public static void CheckMemory() {
        try {
            var availableMemoryGB = GC.GetTotalMemory(false) / 1024 / 1024 / 1024; // In MB
            var totalSystemMemoryGB = Environment.SystemPageSize * (double)Environment.WorkingSet / 1024 / 1024 / 1024;

            // Wenn mehr als 20% des Systemspeichers oder mehr als 1GB für diese Instanz verwendet wird
            if (availableMemoryGB > Math.Min(totalSystemMemoryGB * 0.2, 8)) {
                TrimAllCaches();
                CollectGarbage();
            }
        } catch {
            // Fallback, wenn Speicherabfrage fehlschlägt
            TrimAllCaches();
            CollectGarbage();
        }
    }

    /// <summary>
    /// Kopiert einen Text in die Windows-Zwischenablage (bis zu 10 Versuche).
    /// </summary>
    public static bool CopytoClipboard(string text) {
        //https://stackoverflow.com/questions/68666/clipbrd-e-cant-open-error-when-setting-the-clipboard-from-net

        for (var i = 0; i < 10; i++) {
            try {
                Clipboard.SetText(text);
                return true;
            } catch { /* Clipboard-Zugriff kann fehlschlagen, wird erneut versucht */ }
        }
        return false;
    }

    /// <summary>
    /// Liefert die Nummer des Bildschirms, auf dem der Punkt liegt; 0, wenn keiner getroffen wird.
    /// </summary>
    public static int PointOnScreenNr(Point pointToCheck) {
        for (var zSc = 0; zSc <= Screen.AllScreens.GetUpperBound(0); zSc++) {
            if (pointToCheck.X >= Screen.AllScreens[zSc].Bounds.Left && pointToCheck.Y >= Screen.AllScreens[zSc].Bounds.Top && pointToCheck.X < Screen.AllScreens[zSc].Bounds.Right && pointToCheck.Y < Screen.AllScreens[zSc].Bounds.Bottom) {
                return zSc;
            }
        }
        return 0;
    }

    #region Fields


    private const int HwndInsertAfterTopMost = -1;
    private const int HwndInsertAfterNoTopMost = -2;
    private const int KeyeventfKeydown = 0x0;

    private const int KeyeventfKeyup = 0x2;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoActivate = 0x0010;


    #endregion

    #region Enums

    private enum InputType {
        INPUT_MOUSE = 0,
        INPUT_KEYBOARD = 1,
        INPUT_HARDWARE = 2
    }

    [Flags]
    private enum Mouseeventf {
        MOVE = 0x0001,  // mouse move
        LEFTDOWN = 0x0002,  // left button down
        LEFTUP = 0x0004,  // left button up
        RIGHTDOWN = 0x0008,  // right button down
        RIGHTUP = 0x0010,  // right button up
        MIDDLEDOWN = 0x0020,  // middle button down
        MIDDLEUP = 0x0040,  // middle button up
        XDOWN = 0x0080,  // x button down
        XUP = 0x0100,  // x button down
        WHEEL = 0x0800,  // wheel button rolled
        VIRTUALDESK = 0x4000,  // map to entire virtual desktop
        ABSOLUTE = 0x8000 // absolute move
    }

    #endregion

    #region Methods

    public static void KeyDown(KeyCode k) => _ = keybd_event((byte)k, 0, KeyeventfKeydown, 0);

    public static void KeyUp(KeyCode k) => _ = keybd_event((byte)k, 0, KeyeventfKeyup, 0);



    public static void MouseAction(MouseEventFlags flags, int x, int y) => mouse_event((uint)flags, x, y, 0, 0);

    /// <summary>
    /// Diese Funktion bewegt den Mauscursor an einen bestimmten Punkt.
    /// </summary>
    /// <param name="x">X Koordinate der Position als absoluter Pixelwert</param>
    /// <param name="y">Y Koordinate der Position als absoluter Pixelwert</param>
    /// <returns>Liefert 1 bei Erfolg und 0, wenn der Eingabestream schon blockiert war zurück.</returns>
    public static uint MoveMouse(int x, int y) {
        // Bildschirm Auflösung
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null) { return 0; }
        float screenWidth = screen.Bounds.Width;
        float screenHeight = screen.Bounds.Height;
        var input_Move = new Input {
            type = InputType.INPUT_MOUSE
        };
        input_Move.mi.dx = (int)Math.Round(x * (65535 / screenWidth), 0, MidpointRounding.AwayFromZero);
        input_Move.mi.dy = (int)Math.Round(y * (65535 / screenHeight), 0, MidpointRounding.AwayFromZero);
        input_Move.mi.mouseData = 0;
        input_Move.mi.dwFlags = Mouseeventf.MOVE | Mouseeventf.ABSOLUTE;
        input_Move.mi.time = 0;
        input_Move.mi.dwExtraInfo = GetMessageExtraInfo();
        Input[] input = [input_Move];
        return SendInput(1, input, Marshal.SizeOf(input_Move));
    }



    public static void ShowWindowNoActivate(IntPtr handle) => _ = ShowWindow(handle, (int)Sw.ShowNoActivate);

    /// <summary>
    /// Schaltet den Topmost-Zustand eines Fensters um, ohne es zu aktivieren.
    /// </summary>
    public static void SetWindowTopMost(IntPtr handle, bool topMost) {
        if (handle == IntPtr.Zero) { return; }
        var insertAfter = topMost ? HwndInsertAfterTopMost : HwndInsertAfterNoTopMost;
        _ = SetWindowPos(handle, insertAfter, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }



    [DllImport("user32", EntryPoint = "GetAsyncKeyState", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32", EntryPoint = "GetClassNameA", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, IntPtr lpClassName, int nMaxCount);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int attrValue, int attrSize);

    [DllImport("user32.dll", EntryPoint = "GetMessageExtraInfo", SetLastError = true)]
    private static extern IntPtr GetMessageExtraInfo();

    [DllImport("user32", EntryPoint = "GetParent", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32", EntryPoint = "GetTopWindow", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32", EntryPoint = "GetWindow", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetWindow(IntPtr hwnd, int wCmd);

    [DllImport("user32", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32", EntryPoint = "GetWindowModuleFileNameA", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int GetWindowModuleFileName(IntPtr hWnd, IntPtr pszFileName, int cchFileNameMax);

    [DllImport("user32", EntryPoint = "GetWindowPlacement", SetLastError = true)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WindowPlacement lpplwnd);

    [DllImport("user32", EntryPoint = "GetWindowRect", SetLastError = true)]
    private static extern int GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32", EntryPoint = "GetWindowTextW", ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, IntPtr lpstring, int cch);

    [DllImport("user32", EntryPoint = "GetWindowTextLengthA", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32", EntryPoint = "GetWindowThreadProcessId", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, ref int lpdwProcessId);

    [DllImport("user32", EntryPoint = "IsIconic", ExactSpelling = true, SetLastError = true)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32", EntryPoint = "IsWindowVisible", ExactSpelling = true, SetLastError = true)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32", EntryPoint = "IsZoomed", ExactSpelling = true, SetLastError = true)]
    private static extern bool IsZoomed(IntPtr hWnd);

    // VK_CANCEL = &H3 'Used for control-break processing.
    // '****************
    //    VK_CRSEL = &HF7
    //    VK_EREOF = &HF9
    //    VK_EXECUTE = &H2B
    //    VK_EXSEL = &HF8
    //    VK_NONAME = &HFC
    //    VK_OEM_CLEAR = &HFE
    //    VK_PA1 = &HFD
    //    VK_PROCESSKEY = &HE5
    //    CAPSLOCK_ON = &H80    '  the capslock light is on.
    [DllImport("user32.dll", EntryPoint = "keybd_event", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int keybd_event(byte bVk, byte bScan, int dwFlags, int dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, int dwExtraInfo);

    [DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    /// <summary>
    /// Setzt ein Fenster an eine andere Position
    /// </summary>
    /// <param name="hWnd">Handle des Fensters, das verschoben werden soll.</param>
    /// <param name="hWndInsertAfter">Eine der HWND Konstanten um die neue Position des Fensters festzulegen</param>
    /// <param name="x">Wenn eine neue X-Position festgelegt werden soll, in der Regel wird hier jedoch eine NULL übergeben</param>
    /// <param name="y">Wenn eine neue Y-Position festgelegt werden soll, in der Regel wird hier jedoch eine NULL übergeben</param>
    /// <param name="cx">Die neue Breite des Fensters, inder Regel wird hier jedoch NULL übergeben</param>
    /// <param name="cy">Die neue Höhe des Fensters, in der Regel wird hier jedoch NULL übergeben</param>
    /// <param name="wFlags">einen oder mehrere SWP Konstanten</param>
    /// <returns></returns>
    /// <remarks></remarks>
    [DllImport("user32", EntryPoint = "SetWindowPos", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int SetWindowPos(IntPtr hWnd, int hWndInsertAfter, int x, int y, int cx, int cy, int wFlags);

    [DllImport("user32", EntryPoint = "ShowWindow", ExactSpelling = true, CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int ShowWindow(IntPtr hWnd, int nCmdShow);

    #endregion

    #region Structs

    public struct StrProcess {

        #region Properties

        public string ExeName { get; set; }
        public string Klasse { get; set; }
        public IntPtr MainWindowHandle { get; set; }
        public string MainWindowTitle { get; set; }
        public int Prid { get; set; }

        #endregion
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement {
        public int Length;
        public int Flags;
        public int ShowCmd;
        public Point MinPosition;
        public Point MaxPosition;
        public RECT NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input {
        public InputType type;
        public Mouseinput mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mouseinput {
        public int dx;
        public int dy;
        public int mouseData;
        public Mouseeventf dwFlags;
        public int time;
        public IntPtr dwExtraInfo;
    }

    #endregion
}