// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static BlueBasics.ClassesStatic.IO;

namespace BlueBasics.ClassesStatic;

public static class Develop {

    #region Fields

    internal static readonly Stopwatch _diagSw = Stopwatch.StartNew();
    private static readonly DateTime ProgrammStarted = DateTime.UtcNow;
    private static readonly object SyncLockObject = new();
    private static readonly object _diagFileLock = new();
    private static string _currentTraceLogFile = string.Empty;
    private static bool _deleteTraceLog = true;
    private static ErrorType? _isTraceLogging;
    private static string _lastDebugMessage = string.Empty;
    private static DateTime _lastDebugTime = DateTime.UtcNow;

    /// <summary>
    /// Statische Referenz auf den Shutdown-Timer. Ohne diese Wurzelreferenz würde der
    /// Timer vom GC eingesammelt werden, da er intern nur
    /// schwach referenziert wird – der 12-Stunden-Shutdown würde dann nicht mehr feuern.
    /// </summary>
    private static Timer? _shutdownTimer;

    private static TextWriterTraceListener? _traceListener;

    #endregion

    #region Delegates

    public delegate void MessageDelegate(ErrorType type, object? reference, ImageCode symbol, string message);

    #endregion

    #region Events

    public static event MessageDelegate? MessageDG;

    #endregion

    #region Properties

    public static bool AllReadOnly { get; set; }

    public static bool DiagFlag { get; set; }

    [DefaultValue(false)]
    public static bool Exited { get; private set; }

    /// <summary>
    /// Aktiviert detaillierte Log-Ausgaben während des Beenden-Vorgangs (SaveEnd-Pfad).
    /// Nur wenn TRUE, werden Meldungen über EndLog in das Trace-Log geschrieben.
    /// </summary>
    public static bool ExtendedEndLog { get; set; }


    /// <summary>
    /// Komplette Original-Kultur (de-DE), erfasst als Klon VOR dem Override in StartService.
    /// Bleibt unveraendert (insb. mit Tausendertrennzeichen "."), waehrend CultureInfo.CurrentCulture
    /// nach dem Override ein leeres NumberFormatInfo.NumberGroupSeparator hat.
    /// </summary>
    public static CultureInfo OriginCultureInfo { get; private set; } = new CultureInfo("de-DE");

    public static string OrigingLanguage { get; private set; } = "DE";
    [DefaultValue(false)] private static bool ServiceStarted { get; set; }

    #endregion

    #region Methods

    public static void AbortAppIfStackOverflow() {
        var stackTrace = new StackTrace();
        if (stackTrace.FrameCount > 200) {
            DebugError("Stack-Overflow abgefangen!");
        }
    }

    [DoesNotReturn]
    public static void AbortExe(bool endtracelog) {
        try {
            if (endtracelog) {
                TraceLogging_End();
            }
        } catch { /* TraceLogging kann fehlschlagen, Programm wird sowieso beendet */ }

        Exited = true;
        // http://geekswithblogs.net/mtreadwell/archive/2004/06/06/6123.aspx
        Environment.Exit(1);
    }

    public static string AppExe() => $"{AppPath()}{AppName()}.exe";

    public static string AppName() {
        try {
            var exA = Assembly.GetEntryAssembly();
            if (exA is not null) {
                var name = exA.GetName().Name;
                if (name is not null) {
                    return name;
                }
            }
        } catch { /* Assembly-Information nicht verfügbar */ }
        return "Programm von Christian Peter";
    }

    /// <summary>
    /// Den Pfad aus der die Executable stammt, mit abschließenenden \
    /// </summary>
    /// <returns></returns>
    public static string AppPath() => AppDomain.CurrentDomain.BaseDirectory.NormalizePath();

    /// <summary>
    /// Liefert eine Exception mit der Meldung samt kompaktem Aufruf-Stack — unabhängig von DiagFlag.
    /// </summary>
    public static Exception DebugError(string message) {
        DebugPrint(ErrorType.Error, message);
        return new InvalidOperationException(message);
    }

    /// <summary>
    /// Gibt die Meldung Unbekannte Item aus
    /// </summary>
    /// <param name="warnung"></param>
    public static void DebugPrint(IHasKeyName warnung) => DebugPrint($"Unbekanntes Item: {warnung.KeyName}");

    public static void DebugPrint(string warnung) => DebugPrint(ErrorType.Warning, warnung);

    public static void DebugPrint(ErrorType art, string message, Exception ex) {
        if (art is not ErrorType.Info and not ErrorType.DevelopInfo && IsHostRunning()) { Debugger.Break(); }
        DebugPrint(art, message + "\r\nMeldung: " + ExceptionMitInneren(ex));
    }

    /// <summary>
    /// Liefert Meldung und Stack der Exception inkl. aller Inner- und Aggregate-Exceptions.
    /// </summary>
    private static string ExceptionMitInneren(Exception ex) {
        var result = ex.Message + "\r\n" + ex.StackTrace;

        if (ex is AggregateException aggregate) {
            foreach (var inner in aggregate.InnerExceptions) { result += "\r\n--- Innere Exception ---\r\n" + ExceptionMitInneren(inner); }
        } else if (ex.InnerException is { } inner) {
            result += "\r\n--- Innere Exception ---\r\n" + ExceptionMitInneren(inner);
        }

        return result;
    }

    public static void DebugPrint(string message, Exception warnung) => DebugPrint(ErrorType.Warning, message, warnung);

    public static void DebugPrint<T>(T @enum) where T : Enum => DebugPrint("Ein Wert einer Enumeration konnte nicht verarbeitet werden.\r\nEnumeration: " + @enum.GetType().FullName + "\r\nParameter: " + @enum);

    public static void DebugPrint(ErrorType type, string message) {
        lock (SyncLockObject) {
            try {
                if (_isTraceLogging is not null) {
                    if (_isTraceLogging == ErrorType.Error) { return; }
                    if (type != ErrorType.Error) { return; }
                }
                _isTraceLogging = type;
                if (type == ErrorType.Error) { _lastDebugMessage = string.Empty; }
                if (DateTime.UtcNow.Subtract(_lastDebugTime).TotalSeconds > 5) { _lastDebugMessage = string.Empty; }

                message = message.Replace("<br>", "\r", RegexOptions.IgnoreCase).CreateHtmlCodes();

                var net = type + (";" + message);
                if (net == _lastDebugMessage) {
                    _isTraceLogging = null;
                    return;
                }
                _lastDebugMessage = net;
                _lastDebugTime = DateTime.UtcNow;
                var first = true;
                var tmp = _currentTraceLogFile;
                var strace = new StackTrace(true);
                var nr = 100;
                List<string>? l = null;
                Trace.WriteLine("<tr>");

                switch (type) {
                    case ErrorType.DevelopInfo:
                        if (!IsHostRunning()) {
                            _isTraceLogging = null;
                            return;
                        }
                        Trace.WriteLine("<th><font size = 3>Runtime-Info");
                        nr = 5;
                        break;

                    case ErrorType.Info:
                        Trace.WriteLine("<th><font size = 3>Info");
                        MessageDG?.Invoke(type, null,  ImageCode.Information, message);
                        nr = 5;
                        break;

                    case ErrorType.Warning:
                        MessageDG?.Invoke(type, null,  ImageCode.Warnung, message);

                        if (IsHostRunning()) { Debugger.Break(); }
                        Trace.WriteLine("<th><font color =777700>Warnung<font color =000000>");
                        _deleteTraceLog = false;
                        break;

                    case ErrorType.Error:
                        MessageDG?.Invoke(type, null,  ImageCode.Kritisch, message);
                        if (IsHostRunning()) { Debugger.Break(); }
                        if (!FileExists(tmp)) { l = []; }
                        Trace.WriteLine("<th><font color =FF0000>Fehler<font color =000000>");
                        _deleteTraceLog = false;
                        break;

                    default:
                        MessageDG?.Invoke(type, null,  ImageCode.Sonne, message);
                        Trace.WriteLine("<th>?");
                        _deleteTraceLog = false;
                        break;
                }
                Trace.WriteLine("<br>" + DateTime.UtcNow.ToString1() + " UTC<br>Thread-Id: " + Environment.CurrentManagedThreadId + "</th>");
                Trace.WriteLine("<th ALIGN=LEFT>");
                for (var z = 0; z <= Math.Min(nr + 2, strace.FrameCount - 2); z++) {
                    var frame = strace.GetFrame(z);
                    var method = frame?.GetMethod();
                    if (method is null) { continue; }
                    if (!method.Name.Contains(nameof(DebugPrint))) {
                        if (first) { Trace.WriteLine("<font color =0000FF>"); }
                        var methodInfo = method.ReflectedType?.FullName ?? string.Empty;
                        var methodStr = method.ToString()?.CreateHtmlCodes()?.TrimStart("Void ") ?? string.Empty;
                        Trace.WriteLine("<font size = 1>" + methodInfo.CreateHtmlCodes() + "<font size = 2> " + methodStr + "<br>");
                        l?.Add("<font size = 1>" + methodInfo.CreateHtmlCodes() + "<font size = 2> " + methodStr + "<br>");
                        if (first) { Trace.WriteLine("<font color =000000>"); }
                        first = false;
                    }
                }

                Trace.WriteLine("</th><th ALIGN=LEFT><font size = 3>" + message + "</th>");
                Trace.WriteLine("</tr>");
                if (type == ErrorType.Error) {
                    TraceLogging_End();
                    List<string> endl = [];
                    HTML_AddHead(endl, "Beenden...");
                    endl.Add("<center>");
                    endl.Add("<font size = 10>");
                    endl.Add("Entschuldigen Sie bitte...<br><font size =5><br>");
                    endl.Add("Das Programm <b>" + AppName() + "</b> musste beendet werden.<br>");
                    endl.Add("<br>");
                    endl.Add("<u><b>Grund:</u></b><br>");
                    endl.Add(message);
                    endl.Add("<br>");
                    endl.Add("<font size = 1>");
                    endl.Add("Datum: " + DateTime.Now);
                    if (FileExists(tmp)) {
                        endl.Add("<br>");
                        endl.Add("<a href=\"file://" + tmp + "\">Tracelog öffnen</a>");
                    } else {
                        if (l is not null) { endl.AddRange(l); }
                    }
                    HTML_AddFoot(endl);
                    endl.WriteAllText(TempFile(string.Empty, "Endmeldung", "html"), Encoding.UTF8, true);
                    AbortExe(false);
                    return;
                }
                _isTraceLogging = null;
            } catch { /* TraceLogging-Bereinigung fehlerhaft, nicht kritisch */ }
        }
    }

    public static void Debugprint_BackgroundThread() {
        // DebugPrint("Totes Fenster!");
    }

    public static void DebugPrint_InvokeRequired(bool invokeRequired, [DoesNotReturnIf(true)] bool doEnd) {
        if (!invokeRequired) { return; }
        if (IsHostRunning()) { Debugger.Break(); }

        DebugPrint(doEnd ? ErrorType.Error : ErrorType.Warning, "Es wird von einem Unterthread zugegriffen.");
    }

    public static void DebugPrint_MissingCommand(string command) => DebugPrint("Ein Wert einer Kontextmenü-Befehls konnte nicht verarbeitet werden.\r\nBefehl: " + command);

    public static void DebugPrint_NichtImplementiert([DoesNotReturnIf(true)] bool doEnd) => DebugPrint(doEnd ? ErrorType.Error : ErrorType.Warning,
            "Diese Funktion ist vom Entwickler noch nicht implementiert.");

    public static void DebugPrint_ReadOnly() => DebugPrint("Der Wert ist schreibgeschützt.");

    public static void DebugPrint_RoutineMussUeberschriebenWerden([DoesNotReturnIf(true)] bool doEnd) => DebugPrint(doEnd ? ErrorType.Error : ErrorType.Warning, "Diese Routine muss überschrieben werden.");

    /// <summary>
    /// Liefert Diagnose Daten in die Direktausgabe und in die Datei 'Diagnose.txt' neben der Exe.
    /// Der Stack kann mit 'Stack: {Develop.DiagStack()}' ergänzt werden.
    /// </summary>
    /// <param name="type"></param>
    /// <param name="msg"></param>
    public static void Diagnose(string type, string msg) {
        if (!DiagFlag) { return; }
        var line = $"[{type} {_diagSw.ElapsedMilliseconds}ms T{Environment.CurrentManagedThreadId}] {msg} {DiagStack()}";
        Debug.WriteLine(line);
        try {
            lock (_diagFileLock) {
                File.AppendAllText(AppPath() + "Diagnose.txt", DateTime.Now.ToString1() + " " + line + Environment.NewLine);
            }
        } catch { /* Schreibfehler der Diagnose-Datei ignorieren */ }
    }

    /// <summary>
    /// Baut den kompakten Aufruf-Stack; skipFrames zählt ab dieser Routine.
    /// </summary>
    public static string DiagStack(int skipFrames = 1, int maxFrames = 8) {
        var frames = new StackTrace(skipFrames, false).GetFrames();
        if (frames is null) { return string.Empty; }

        var names = new List<string>();
        foreach (var f in frames) {
            if (names.Count >= maxFrames) { break; }
            names.Add(f.GetMethod()?.Name ?? "?");
        }
        return string.Join(" <- ", names);
    }

    [ThreadStatic]
    private static bool _processingMessages;

    /// <summary>
    /// Verarbeitet pro Aufruf bis zu 64 Windows-Nachrichten auf dem aktuellen Thread.
    /// Verschachtelte Aufrufe und andere Plattformen überspringen die Verarbeitung.
    /// </summary>
    public static void DoEvents() {
        const uint wmQuit = 0x0012;
        if (!OperatingSystem.IsWindows() || _processingMessages) { return; }

        _processingMessages = true;
        try {
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < 64 && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 10; i++) {
                if (!PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE)) { break; }
                if (msg.message == wmQuit) {
                    // Die äußere Nachrichtenschleife benötigt den Exitcode.
                    PostQuitMessage(unchecked((int)msg.wParam.ToInt64()));
                    break;
                }
                _ = TranslateMessage(ref msg);
                _ = DispatchMessage(ref msg);
            }
        } finally {
            _processingMessages = false;
        }
    }

    /// <summary>
    /// Schreibt eine detaillierte Log-Meldung in das Trace-Log, ABER nur wenn
    /// ExtendedEndLog aktiviert ist. Gedacht für Diagnose des Beenden-Pfads.
    /// </summary>
    public static void EndLog(string message) {
        if (!ExtendedEndLog) { return; }
        DebugPrint(ErrorType.Info, message);
    }

    public static async Task<T?> GetSafePropertyValueAsync<T>(Func<T> propertyFunc) {
        if (propertyFunc is null) {
            DebugError("Die Eigenschaft darf nicht null sein.");
            return default;
        }

        try {
            var context = SynchronizationContext.Current;

            // Wenn wir bereits auf dem UI-Thread sind, direkt ausführen
            if (IsUiSynchronizationContext(context)) { return propertyFunc(); }

            // Nicht auf UI-Thread - zum UI-Thread marshallen
            if (context is not null) {
                var tcs = new TaskCompletionSource<T?>();

                context.Post(_ => {
                    try {
                        var result = propertyFunc();
                        tcs.SetResult(result);
                    } catch (Exception ex) {
                        tcs.SetException(ex);
                    }
                }, null);

                return await tcs.Task;
            }

            // Fallback: Kein SynchronizationContext - in Background Thread ausführen
            return await Task.Run(propertyFunc);
        } catch (Exception ex) {
            DebugError($"Fehler beim Abrufen der Eigenschaft: {ex.Message}");
            return default;
        }
    }

    /// <summary>
    /// Sekunden seit der letzten Benutzereingabe; ohne user32 (headless) gilt der Benutzer als aktiv.
    /// </summary>
    public static int GetUserIdleSeconds() {
        if (!OperatingSystem.IsWindows()) { return 0; }

        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) { return 0; }
        return (int)(unchecked((uint)Environment.TickCount - info.dwTime) / 1000u);
    }

    private const uint PM_REMOVE = 0x0001;

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint messageFilterMin, uint messageFilterMax, uint removeMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    /// <summary>
    /// True, wenn der SynchronizationContext der WinForms-UI-Kontext ist (Typ-Prüfung per Name, plattformneutral kompilierbar).
    /// </summary>
    private static bool IsUiSynchronizationContext(SynchronizationContext? context) =>
        context?.GetType().Name == "WindowsFormsSynchronizationContext";

    public static async Task InvokeAsync(Action action) {
        if (action is null) {
            DebugError("Die Action darf nicht null sein.");
            return;
        }

        try {
            var context = SynchronizationContext.Current;

            // Wenn wir bereits auf dem UI-Thread sind, direkt ausführen
            if (IsUiSynchronizationContext(context)) {
                action();
                return;
            }

            // Nicht auf UI-Thread - zum UI-Thread marshallen
            if (context is not null) {
                var tcs = new TaskCompletionSource<bool>();

                context.Post(_ => {
                    try {
                        action();
                        tcs.SetResult(true);
                    } catch (Exception ex) {
                        tcs.SetException(ex);
                    }
                }, null);

                await tcs.Task;
                return;
            }

            // Fallback: Kein SynchronizationContext - in Background Thread ausführen
            await Task.Run(action);
        } catch (Exception ex) {
            DebugError($"Fehler beim Ausführen der Action: {ex.Message}");
        }
    }

     public static bool IsAllreadyRunning() => Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).GetUpperBound(0) > 0;

    public static bool IsHostRunning() => Debugger.IsAttached;

    public static void Message(ErrorType type, object? reference, ImageCode symbol, string message) => MessageDG?.Invoke(type, reference, symbol, message);

    public static void StartService() {
        if (ServiceStarted) { return; }
        ServiceStarted = true;

        OrigingLanguage = Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName.ToUpperInvariant();

        OriginCultureInfo = (CultureInfo)Thread.CurrentThread.CurrentUICulture.Clone();

        var ci = new CultureInfo("de-DE");
        ci.NumberFormat.CurrencyGroupSeparator = string.Empty;
        ci.NumberFormat.NumberGroupSeparator = string.Empty;
        ci.NumberFormat.PercentGroupSeparator = string.Empty;
        ci.NumberFormat.NumberDecimalSeparator = ",";
        Thread.CurrentThread.CurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;

        TraceLogging_Start(TempFile(string.Empty, AppName() + "-Trace.html"));

        // WICHTIG: Timer muss im statischen Field _shutdownTimer gehalten werden.
        // System.Threading.Timer wird sonst vom GC eingesammelt und der
        // 12-Stunden-Shutdown feuert nicht mehr.
        _shutdownTimer = new Timer(_ => CloseAfter12Hours(), null, 60000, 60000);
    }

    public static void TraceLogging_End() {
        try {
            if (!string.IsNullOrEmpty(_currentTraceLogFile)) {
                // Trace-Log soll umgeleitet werden
                Trace.WriteLine("    </table>");
                Trace.WriteLine("  </body>");
                Trace.WriteLine(" </html>");

                if (_traceListener is not null) {
                    Trace.Listeners.Remove(_traceListener);
                    _traceListener.Flush();
                    _traceListener.Close();
                    _traceListener.Dispose();
                    _traceListener = null;
                }

                if (_deleteTraceLog && FileExists(_currentTraceLogFile)) { DeleteFile(_currentTraceLogFile, false); }
            }
        } catch { /* TraceLogging_End: Fehler beim Schliessen des TraceListeners */ }
        _currentTraceLogFile = string.Empty;
        _deleteTraceLog = true;
    }

    public static void TraceLogging_Start(string traceFileName) {
        TraceLogging_End();
        _deleteTraceLog = true;
        if (FileExists(_currentTraceLogFile)) { DeleteFile(_currentTraceLogFile, false); }
        _currentTraceLogFile = TempFile(traceFileName);
        _traceListener = new TextWriterTraceListener(_currentTraceLogFile);
        Trace.Listeners.Add(_traceListener);
        try {
            Trace.AutoFlush = true;
            Trace.WriteLine("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\"");
            Trace.WriteLine("\"http://www.w3.org/TR/html4/strict.dtd\">");
            Trace.WriteLine("<html>");
            Trace.WriteLine("  <head>");
            Trace.WriteLine("    <title>Tracelog</title>");
            Trace.WriteLine("  </head>");
            Trace.WriteLine("<body>");
            Trace.WriteLine("  <Font face=\"Arial\" Size=\"2\">");
            Trace.WriteLine("  <table border=\"1\" cellspacing=\"1\" cellpadding=\"1\" align=\"left\">");
        } catch { /* TraceLogging_Start: Fehler beim Schreiben des HTML-Headers */ }

        _lastDebugMessage = string.Empty;
    }

    private static void CloseAfter12Hours() {
        try {
            if (Ending) { return; }
            if (DateTime.UtcNow.Subtract(ProgrammStarted).TotalHours <= 12) { return; }
            if (IsHostRunning()) { return; }

            DebugPrint(ErrorType.Info, "Das Programm wird nach 12 Stunden automatisch geschlossen.");
            AbortExe(true);
        } catch (Exception ex) {
            // Letzte Absicherung: Wenn beim geordneten Beenden etwas schiefgeht,
            // Prozess hart terminieren, damit der 12h-Shutdown garantiert durchkommt.
            try { DebugPrint(ErrorType.Error, "Fehler beim 12-Stunden-Shutdown.", ex); } catch { /* Logging darf nicht blockieren */ }
            Environment.FailFast("Fehler beim 12-Stunden-Shutdown.", ex);
        } finally {
            // GC.KeepAlive ist ein No-Op zur Laufzeit, dokumentiert aber, dass _shutdownTimer
            // bewusst nur als Root-Referenz gehalten wird, damit der Timer nicht eingesammelt wird.
            GC.KeepAlive(_shutdownTimer);
        }
    }

    private static void HTML_AddFoot(List<string> l) {
        l.Add("  </body>");
        l.Add("</html>");
    }

    private static void HTML_AddHead(List<string> l, string title) {
        l.Add("<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\"");
        l.Add("\"http://www.w3.org/TR/html4/strict.dtd\">");
        l.Add("<html>");
        l.Add("  <head>");
        l.Add("    <title>" + title + "</title>");
        l.Add("  </head>");
        l.Add("<body>");
    }

    #endregion

    #region Structs

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO {
        public uint cbSize;
        public uint dwTime;
    }

    #endregion
}