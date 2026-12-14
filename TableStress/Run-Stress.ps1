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
    $TargetDir = Join-Path ([System.IO.Path]::GetTempPath()) ("TableStress\Run-" + (Get-Date -Format "yyyy-MM-dd-HH-mm-ss"))
}

# Alle Pfade absolut auflösen: Die Instanzen starten mit dem Ziel-Ordner als
# Arbeitsverzeichnis — relative Pfade würden dort falsch zusammengesetzt.
$ExePath = [System.IO.Path]::GetFullPath($ExePath)
$SourceTable = [System.IO.Path]::GetFullPath($SourceTable)
$TargetDir = [System.IO.Path]::GetFullPath($TargetDir)

if (-not (Test-Path $ExePath)) { throw "TableStress.exe nicht gefunden: $ExePath" }
if (-not (Test-Path $SourceTable)) { throw "Quell-Tabelle nicht gefunden: $SourceTable" }

# Frischen Ziel-Ordner anlegen
if (Test-Path $TargetDir) { Remove-Item $TargetDir -Recurse -Force }
New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

# Tabelle + Datenordner kopieren (der Test verändert die Tabelle!)
Copy-Item $SourceTable $TargetDir
$sourceDataDir = [System.IO.Path]::Combine((Split-Path $SourceTable -Parent), [System.IO.Path]::GetFileNameWithoutExtension($SourceTable))
if (Test-Path $sourceDataDir) { Copy-Item $sourceDataDir $TargetDir -Recurse }

$table = Join-Path $TargetDir (Split-Path $SourceTable -Leaf)
Write-Host "Stresstest gegen Kopie: $table (Modus $Mode)"

# Gespeicherte Skript-Fehler der Kopie freigeben (Setup-Schritt vor der Runde).
# Skripte mit Fehlerstand blockieren sonst Zeilen-Anlage und Skript-Ausführung.
& $ExePath --resetscripts $table
if ($LASTEXITCODE -ne 0) { throw "resetscripts fehlgeschlagen (ExitCode $LASTEXITCODE) — Runde abgebrochen" }

# 10 Instanzen mit 3 Sekunden Versatz starten
$procs = @()
for ($i = 0; $i -lt 10; $i++) {
    $p = Start-Process -FilePath $ExePath -ArgumentList @("`"$table`"", "$i", $Mode) -WorkingDirectory $TargetDir -PassThru -NoNewWindow
    $null = $p.Handle    # Handle cachen, damit ExitCode nach WaitForExit lesbar ist
    $procs += $p
    Write-Host ("Gestartet: Benutzer B{0} (PID {1})" -f $i, $p.Id)
    Start-Sleep -Seconds 3
}

Write-Host "Warte auf alle 10 Läufe (je ~10-11 Minuten)..."
foreach ($p in $procs) { $p.WaitForExit() }

Write-Host "Alle Läufe beendet. ExitCodes:"
foreach ($p in $procs) { Write-Host ("PID {0}: ExitCode {1}" -f $p.Id, $p.ExitCode) }
