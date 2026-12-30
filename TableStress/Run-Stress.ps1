# Stresstest-Lauf für BlueTable: Kopiert die Test-Tabelle in einen frischen Ordner
# und startet 10 TableStress-Instanzen (B0..B9) im 3-Sekunden-Abstand.
# Aufruf: powershell -ExecutionPolicy Bypass -File Run-Stress.ps1 <exe-pfad> <quelle-btb> [ziel-ordner]
param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][string]$SourceTable,
    [string]$TargetDir = "",
    [string]$Mode = "--chunk"
)

$ErrorActionPreference = "Stop"

# Ziel-Ordner: standardmäßig im Temp-Bereich, damit das Projektverzeichnis frei von
# Test-Artefakten bleibt (Protokolle, Traces und Verify-Berichte landen dort ebenfalls).
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path ([System.IO.Path]::GetTempPath()) ("TableStress\Run-" + (Get-Date -Format "yyyy-MM-dd-HH-mm-ss-fff"))
}

# Alle Pfade absolut auflösen: Die Instanzen starten mit dem Ziel-Ordner als
# Arbeitsverzeichnis — relative Pfade würden dort falsch zusammengesetzt.
$ExePath = [System.IO.Path]::GetFullPath($ExePath)
$SourceTable = [System.IO.Path]::GetFullPath($SourceTable)
$TargetDir = [System.IO.Path]::GetFullPath($TargetDir)

if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) { throw "TableStress.exe nicht gefunden: $ExePath" }
if (-not (Test-Path -LiteralPath $SourceTable -PathType Leaf)) { throw "Quell-Tabelle nicht gefunden: $SourceTable" }

# Frischen Ziel-Ordner anlegen und vorhandene Daten unangetastet lassen.
New-Item -ItemType Directory -Path $TargetDir | Out-Null

# Tabelle + Datenordner kopieren (der Test verändert die Tabelle!)
Copy-Item -LiteralPath $SourceTable -Destination $TargetDir
$sourceDataDir = [System.IO.Path]::Combine((Split-Path $SourceTable -Parent), [System.IO.Path]::GetFileNameWithoutExtension($SourceTable))
if (Test-Path -LiteralPath $sourceDataDir -PathType Container) {
    Copy-Item -LiteralPath $sourceDataDir -Destination $TargetDir -Recurse
}

$table = Join-Path $TargetDir (Split-Path $SourceTable -Leaf)
Write-Host "Stresstest gegen Kopie: $table (Modus $Mode)"

# Gespeicherte Skript-Fehler der Kopie freigeben (Setup-Schritt vor der Runde).
# Skripte mit Fehlerstand blockieren sonst Zeilen-Anlage und Skript-Ausführung.
$setup = Start-Process -FilePath $ExePath -ArgumentList @("--resetscripts", "`"$table`"") -WorkingDirectory $TargetDir -WindowStyle Hidden -PassThru
try {
    if (-not $setup.WaitForExit(120000)) {
        $setup.Kill()
        $null = $setup.WaitForExit(10000)
        throw "resetscripts nach zwei Minuten abgebrochen (PID $($setup.Id))"
    }
    if ($setup.ExitCode -ne 0) { throw "resetscripts fehlgeschlagen (ExitCode $($setup.ExitCode)) — Runde abgebrochen" }
} finally {
    $setup.Dispose()
}

# 10 Instanzen mit 3 Sekunden Versatz starten
$procs = @()
$fehler = 0
try {
    for ($i = 0; $i -lt 10; $i++) {
        if ($i -gt 0) { Start-Sleep -Seconds 3 }
        $p = Start-Process -FilePath $ExePath -ArgumentList @("`"$table`"", "$i", $Mode) -WorkingDirectory $TargetDir -PassThru -WindowStyle Hidden
        $procs += $p
        $null = $p.Handle    # Handle für den ExitCode auch nach Prozessende halten.
        Write-Host ("Gestartet: Benutzer B{0} (PID {1})" -f $i, $p.Id)
    }

    Write-Host "Warte auf alle 10 Läufe (je ~10-11 Minuten)..."
    # Gemeinsame Obergrenze, falls bereits der Start oder der Watchdog hängt.
    $wartezeit = [System.Diagnostics.Stopwatch]::StartNew()
    foreach ($p in $procs) {
        $rest = [Math]::Max(0L, 720000L - $wartezeit.ElapsedMilliseconds)
        if (-not $p.WaitForExit([int]$rest)) {
            Write-Warning "Zeitüberschreitung bei PID $($p.Id)"
            $fehler++
            continue
        }
        Write-Host ("PID {0}: ExitCode {1}" -f $p.Id, $p.ExitCode)
        if ($p.ExitCode -ne 0) { $fehler++ }
    }
} finally {
    # Auch bei einem Startfehler nur die eigenen, noch laufenden Prozesse beenden.
    foreach ($p in $procs) {
        try {
            if (-not $p.HasExited) {
                $p.Kill()
                if (-not $p.WaitForExit(10000)) { throw "PID $($p.Id) konnte nicht beendet werden" }
            }
        } catch {
            Write-Warning $_
            $fehler++
        } finally {
            $p.Dispose()
        }
    }
}
if ($fehler -gt 0) { throw "$fehler Fehler bei den Stresstest-Prozessen" }
