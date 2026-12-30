# TableStress — Protokoll-Auswertung
# usage: ProtokollAuswertung.ps1 -Ordner <pfad> [-Minuten 30]
# Liest alle Stress-Protokolle (B*-*.txt) im Ordner und fasst zusammen:
# FEHLER-Zeilen, MELDUNG-Klassen, Aktions-Zähler, FRAGMENTE-Zeilen und fehlende ENDE-Zeilen.
param(
    [Parameter(Mandatory = $true)][string]$Ordner,
    [int]$Minuten = 30
)

$ErrorActionPreference = 'Stop'
$grenze = (Get-Date).AddMinutes(-$Minuten)
$protokolle = @(Get-ChildItem -LiteralPath $Ordner -Filter "B*-*.txt" -File |
    Where-Object { $_.LastWriteTime -ge $grenze } |
    Sort-Object LastWriteTime)

if (-not $protokolle) {
    Write-Output "KEINE PROTOKOLLE gefunden in $Ordner (seit $grenze)"
    exit 1
}

$fehlerGesamt = 0
$warnGesamt = 0
$benutzer = @{}

foreach ($p in $protokolle) {
    $zeilen = @(Get-Content -LiteralPath $p.FullName -Encoding UTF8)
    $erste = $zeilen[0]
    $name = ($p.BaseName -split '-', 2)[0]
    $benutzer[$name]++
    $fehler = @($zeilen -match '^[^|]+\|[^|]+\|(?:(?:FEHLER|WATCHDOG|UNBEKANNT)\||[^|]+\|.*(?:FEHLER:|Fehlgeschlagen:|Skripte gesperrt|Syntaxfehler in |Name ungültig:))')
    $warn = @($zeilen -match '^[^|]+\|[^|]+\|(?:MELDUNG|WARNUNG|INFO)\|')
    $ende = @($zeilen -match '^[^|]+\|[^|]+\|ENDE\|')
    $frag = @($zeilen -match '^[^|]+\|[^|]+\|FRAGMENTE\|')
    $aktionen = @($zeilen | ForEach-Object { ($_ -split '\|', 4)[2] } | Group-Object | Sort-Object Count -Descending)

    Write-Output ("")
    Write-Output ("=== {0}  ({1} Zeilen) ===" -f $p.Name, $zeilen.Count)
    Write-Output ("    Erste Zeile: {0}" -f $erste)

    if ($erste -notmatch '^[^|]+\|[^|]+\|DEBUGLOG\|(.+)$' -or
        -not (Test-Path -LiteralPath $Matches[1] -PathType Leaf)) {
        $fehler += "DEBUGLOG oder Trace-Datei fehlt"
    } else {
        $tracePfad = $Matches[1]
        $erwartet = Join-Path $p.DirectoryName ("Trace-" + $p.BaseName + ".html")
        if ($tracePfad -ne $erwartet) {
            $fehler += "Trace-Datei gehört nicht zum Lauf von $name"
        } else {
            $trace = Get-Content -LiteralPath $tracePfad -Raw -Encoding UTF8
            if (-not $trace -or $trace -notmatch '<title>Tracelog</title>' -or $trace -notmatch '</html>\s*$') {
                $fehler += "Unvollständige Trace-Datei für $name"
            }
            if ($trace -match '<th><font [^>]+>(Runtime-Info|Info|Warnung|Fehler)') {
                $fehler += "Trace enthält $($Matches[1]) in $tracePfad"
            }
        }
    }
    if (@($zeilen -match '\|START\|Watchdog gestartet PID=\d+').Count -ne 1) {
        $fehler += "Watchdog-Start fehlt oder ist nicht eindeutig"
    }
    if ($ende.Count -ne 1 -or $ende[0] -notmatch 'Ticks=[1-9]\d* reguläres Ende nach 10 Minuten') {
        $fehler += "Kein eindeutiges reguläres ENDE (Watchdog-Abbruch oder Absturz?)"
    }

    $aktionText = ($aktionen | ForEach-Object { "{0}={1}" -f $_.Name, $_.Count }) -join " "
    Write-Output ("    Aktionen: {0}" -f $aktionText)

    foreach ($f in $frag) { Write-Output ("    {0}" -f $f) }

    if ($fehler.Count -gt 0) {
        $fehlerGesamt += $fehler.Count
        Write-Output ("    --- {0} FEHLER:" -f $fehler.Count)
        foreach ($f in ($fehler | Select-Object -First 30)) { Write-Output ("    {0}" -f $f) }
        if ($fehler.Count -gt 30) { Write-Output ("    ... {0} weitere FEHLER unterdrückt" -f ($fehler.Count - 30)) }
    }

    if ($warn.Count -gt 0) {
        $warnGesamt += $warn.Count
        $klassen = $warn | ForEach-Object { ($_ -split '\|')[3] } | Group-Object | Sort-Object Count -Descending
        Write-Output ("    --- {0} Warnungen:" -f $warn.Count)
        foreach ($k in $klassen | Select-Object -First 15) {
            $beispiel = ($warn | Where-Object { ($_ -split '\|')[3] -eq $k.Name } | Select-Object -First 1)
            Write-Output ("    {0}x {1}" -f $k.Count, $beispiel)
        }
    }
}

foreach ($i in 0..9) {
    if ($benutzer["B$i"] -ne 1) {
        Write-Output "Fehlendes oder mehrfaches Protokoll für B$i"
        $fehlerGesamt++
    }
}
if ($protokolle.Count -ne 10) { $fehlerGesamt++ }
Write-Output ("")
Write-Output ("SUMME: {0} Protokolle, {1} FEHLER, {2} Warnungen" -f $protokolle.Count, $fehlerGesamt, $warnGesamt)
if ($fehlerGesamt -gt 0 -or $warnGesamt -gt 0) { exit 2 } else { exit 0 }
