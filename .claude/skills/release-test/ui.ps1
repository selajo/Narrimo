# Hilfsbefehle für den Release-Test auf dem Gerät (PowerShell 7).
#   ./ui.ps1 dump                 sichtbare Elemente mit Text/Beschreibung und Mittelpunkt
#   ./ui.ps1 tap "Text"           Element mit diesem Text (oder dieser Beschreibung) antippen, exakt vor Teiltreffer
#   ./ui.ps1 taptoast "Text" ID   antippen und nach 1 s Screenshot (für Toasts, die uiautomator nicht sieht)
#   ./ui.ps1 tapxy 540 1200      Koordinate antippen
#   ./ui.ps1 wait "Text" [sek]    warten, bis der Text sichtbar ist (Standard 10 s)
#   ./ui.ps1 shot name            Screenshot des Hauptdisplays nach <Scratchpad>/shots/name.png
#   ./ui.ps1 scroll [down|up]     eine Bildschirmhöhe weiter scrollen
#   ./ui.ps1 back | home         Zurück- bzw. Home-Taste
#   ./ui.ps1 type "Text"          Text in das fokussierte Feld tippen
#   ./ui.ps1 logmark              Logcat leeren (Beginn eines Testfalls)
#   ./ui.ps1 crashes              Abstürze/ANRs/unbehandelte .NET-Ausnahmen seit logmark; Exit 1, wenn welche da sind
#   ./ui.ps1 apkcheck [apk]       prüft, ob genau diese Release-APK installiert ist (Hash, nicht debuggable, Version)
#   ./ui.ps1 alive               prüft, ob der App-Prozess läuft

param([Parameter(Mandatory)][string]$Cmd, [string]$Arg1, [string]$Arg2)

$ErrorActionPreference = 'Stop'
$Package = 'de.brosef.narrimo'
$MainDisplay = '4633128672291735937'   # Hauptbildschirm des Foldables, siehe Memory android-build-and-device
$ShotDir = if ($env:NARRIMO_SHOTS) { $env:NARRIMO_SHOTS } else { Join-Path ([IO.Path]::GetTempPath()) 'narrimo-release-test' }

function Get-UiNodes {
    adb shell uiautomator dump /sdcard/narrimo_ui.xml | Out-Null
    $xml = [xml]((adb exec-out cat /sdcard/narrimo_ui.xml) -join '')
    foreach ($n in $xml.SelectNodes('//node')) {
        # Icon-Knöpfe haben als Text ein Zeichen der Symbolschrift (Private Use Area); dann zählt die Beschreibung.
        $isGlyph = $n.text -and $n.text -match '^[-\s]+$'
        $label = if ($n.text -and -not $isGlyph) { $n.text } elseif ($n.'content-desc') { $n.'content-desc' } else { '' }
        if (-not $label) { continue }
        if ($n.bounds -notmatch '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') { continue }
        [pscustomobject]@{
            Label = $label
            X = [int](([int]$Matches[1] + [int]$Matches[3]) / 2)
            Y = [int](([int]$Matches[2] + [int]$Matches[4]) / 2)
            Pkg = $n.package
            Click = $n.clickable
        }
    }
}

function Find-Node([string]$text) {
    $nodes = @(Get-UiNodes)
    # Reihenfolge: exakt mit Groß-/Kleinschreibung, exakt ohne, dann Teiltreffer.
    $hit = $nodes | Where-Object Label -ceq $text | Select-Object -First 1
    if (-not $hit) { $hit = $nodes | Where-Object Label -eq $text | Select-Object -First 1 }
    if (-not $hit) { $hit = $nodes | Where-Object { $_.Label -like "*$text*" } | Select-Object -First 1 }
    $hit
}

switch ($Cmd) {
    'dump' {
        Get-UiNodes | ForEach-Object {
            $l = if ($_.Label.Length -gt 70) { $_.Label.Substring(0, 67) + '...' } else { $_.Label }
            '{0,-72} {1,5} {2,5} {3}' -f $l, $_.X, $_.Y, $(if ($_.Click -eq 'true') { 'klickbar' } else { '' })
        }
    }
    # Scrollen: "down" holt weiter unten liegenden Inhalt nach oben, "up" umgekehrt.
    'scroll' {
        if ($Arg1 -eq 'up') { adb shell input swipe 540 800 540 1900 300 } else { adb shell input swipe 540 1900 540 800 300 }
    }
    'tap' {
        $n = Find-Node $Arg1
        if (-not $n) { Write-Error "Nicht gefunden: '$Arg1'" }
        adb shell input tap $n.X $n.Y
        "getippt: '$($n.Label)' bei $($n.X),$($n.Y)"
    }
    # Antippen und nach ~1 s einen Screenshot machen: Toasts tauchen in uiautomator nicht auf und sind nach 2–3 s weg.
    'taptoast' {
        $n = Find-Node $Arg1
        if (-not $n) { Write-Error "Nicht gefunden: '$Arg1'" }
        adb shell input tap $n.X $n.Y
        Start-Sleep -Milliseconds 1000
        & $PSCommandPath shot $(if ($Arg2) { $Arg2 } else { 'toast' })
    }
    'tapxy' { adb shell input tap $Arg1 $Arg2 }
    'wait' {
        $limit = (Get-Date).AddSeconds($(if ($Arg2) { [int]$Arg2 } else { 10 }))
        while ((Get-Date) -lt $limit) {
            if (Find-Node $Arg1) { "sichtbar: '$Arg1'"; exit 0 }
            Start-Sleep -Milliseconds 700
        }
        Write-Error "Nach Wartezeit nicht sichtbar: '$Arg1'"
    }
    'shot' {
        New-Item -ItemType Directory -Force $ShotDir | Out-Null
        $file = Join-Path $ShotDir "$Arg1.png"
        # Über cmd umleiten, sonst verfälscht PowerShell die Binärdaten.
        cmd /c "adb exec-out screencap -p -d $MainDisplay > `"$file`""
        $file
    }
    'back' { adb shell input keyevent KEYCODE_BACK }
    'home' { adb shell input keyevent KEYCODE_HOME }
    'type' { adb shell input text ($Arg1 -replace ' ', '%s') }
    'logmark' { adb logcat -c; 'logcat geleert' }
    'crashes' {
        $log = adb logcat -d -v brief 'AndroidRuntime:E' 'DOTNET:E' 'mono-rt:E' 'monodroid:E' 'libc:F' 'DEBUG:F' 'ActivityManager:E' '*:S'
        $hits = $log | Select-String -Pattern 'FATAL|Unhandled|SIGSEGV|SIGABRT|ANR in|Exception' -Context 0, 15
        if ($hits) { $hits | Out-String -Width 220; exit 1 }
        'keine Abstürze im Log'
    }
    # Prüft, ob genau diese Release-APK installiert ist: gleiche SHA-256, nicht debuggable, Version wie in der csproj.
    'apkcheck' {
        $root = Resolve-Path (Join-Path $PSScriptRoot '..\..\..')
        $apk = if ($Arg1) { $Arg1 } else { Join-Path $root 'Bard.App\bin\Release\net11.0-android\de.brosef.narrimo-Signed.apk' }
        if (-not (Test-Path $apk)) { Write-Error "Lokale APK fehlt: $apk" }
        $ok = $true
        $local = (Get-FileHash $apk -Algorithm SHA256).Hash.ToLower()
        $path = ((adb shell pm path $Package) -replace '^package:', '' | Where-Object { $_ -like '*base.apk' } | Select-Object -First 1).Trim()
        if (-not $path) { Write-Error "App $Package ist nicht installiert" }
        $remote = ((adb shell sha256sum $path) -split '\s+')[0]
        $built = (Get-Item $apk).LastWriteTime
        "lokal:      $local  ($apk, gebaut $built)"
        "installiert: $remote"
        if ($local -ne $remote) { 'FEHLER: installierte APK ist nicht die lokale Release-APK'; $ok = $false }
        $info = adb shell dumpsys package $Package
        if ($info -match 'pkgFlags=\[[^\]]*DEBUGGABLE') { 'FEHLER: installierte App ist debuggable (Debug-Build)'; $ok = $false }
        $csproj = Get-Content (Join-Path $root 'Bard.App\Bard.App.csproj') -Raw
        $wantName = [regex]::Match($csproj, '<ApplicationDisplayVersion>([^<]+)').Groups[1].Value
        $wantCode = [regex]::Match($csproj, '<ApplicationVersion>([^<]+)').Groups[1].Value
        $haveName = ([regex]::Match(($info -join "`n"), 'versionName=(\S+)')).Groups[1].Value
        $haveCode = ([regex]::Match(($info -join "`n"), 'versionCode=(\d+)')).Groups[1].Value
        "Version:    installiert $haveName ($haveCode), csproj $wantName ($wantCode)"
        if ($haveName -ne $wantName -or $haveCode -ne $wantCode) { 'FEHLER: Version passt nicht zur csproj'; $ok = $false }
        $lastCode = [datetime](git -C $root log -1 --format=%ci -- Bard.App Bard.Core)
        if ($built -lt $lastCode) { "FEHLER: APK ($built) ist älter als der letzte Code-Commit ($lastCode)"; $ok = $false }
        if ($ok) { 'apkcheck OK: die Release-APK ist installiert' } else { exit 1 }
    }
    'alive' {
        $procId = adb shell pidof $Package
        if ($procId) { "läuft (pid $procId)" } else { Write-Error 'App-Prozess läuft nicht' }
    }
    default { Write-Error "Unbekannter Befehl: $Cmd" }
}
