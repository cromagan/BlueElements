// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Threading;

namespace BlueControls.Classes;

/// <summary>
/// Bewegt den Mauszeiger im Minuten-Abstand um ein Pixel, abwechselnd nach links und nach rechts —
/// aber nur, solange der Benutzer die Maus mindestens eine Minute nicht selbst bewegt hat.
/// </summary>
public sealed class MouseJiggler : IDisposable {

    #region Fields

    /// <summary>
    /// Die Idle-Zeit in Sekunden, nach der ein Versatz ausgelöst wird.
    /// </summary>
    private const int IdleSekunden = 60;

    private readonly System.Threading.Timer _timer;

    private bool _moveRight;

    #endregion

    #region Constructors

    public MouseJiggler() => _timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);

    #endregion

    #region Properties

    /// <summary>
    /// True, solange der Versatz aktiv ist.
    /// </summary>
    public bool IsActive { get; private set; }

    #endregion

    #region Methods

    public void Start() {
        IsActive = true;
        _timer.Change(1000, 1000);
    }

    public void Stop() {
        IsActive = false;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Dispose() {
        Stop();
        _timer.Dispose();
    }

    /// <summary>
    /// Setzt den Cursor um ein Pixel zurück, sobald die Idle-Zeit erreicht ist. Der eigene Versatz zählt
    /// als Eingabe und setzt die Idle-Zeit zurück, dadurch ergibt sich automatisch genau ein Versatz pro Minute.
    /// Bewusst via Eingabe-Injektion (WindowsRemoteControl.MouseAction) statt Cursor.Position,
    /// denn SetCursorPos zählt nicht als Eingabe.
    /// </summary>
    private void Tick(object? state) {
        if (!IsActive || Develop.GetUserIdleSeconds() < IdleSekunden) { return; }

        WindowsRemoteControl.MouseAction(MouseEventFlags.MOUSEEVENTF_MOVE, _moveRight ? 1 : -1, 0);
        _moveRight = !_moveRight;
    }

    #endregion
}
