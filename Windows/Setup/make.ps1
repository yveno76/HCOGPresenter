# Makes "Release\HCOG Presenter Setup.exe": one file that installs the app on a PC with nothing else on it, offline.
# The .NET runtime inside it is the newest 9.0 one installed on this PC.
# -Test also installs it to a temporary folder, runs the app's own checks on that copy, and uninstalls it. That takes about
# 400 MB; -TestIn chooses another drive for it. The test's small library and report stay there.
param([switch]$Test, [string]$TestIn = [IO.Path]::GetTempPath())
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$here = $PSScriptRoot
$root = $null
$work = Join-Path ([IO.Path]::GetTempPath()) 'HCOG Presenter build'
$out = Join-Path $here '..\Release\HCOG Presenter Setup.exe'
function Assert-Ok($what, $ok) { if (-not $ok) { throw "Failed: $what" }; "ok  $what" }

if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $work, (Split-Path $out) | Out-Null
try {
    # Publishing, unlike building, makes the app look for .NET in its own folder first.
    & dotnet publish (Join-Path $here '..\HCOGPresenter.csproj') -c Release --artifacts-path $work -v q -nologo
    Assert-Ok 'the app builds' ($LASTEXITCODE -eq 0)
    $stub = Join-Path $work 'Setup.exe'
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /utf8output /codepage:65001 /target:winexe /optimize "/out:$stub" "/win32manifest:$here\setup.manifest" `
        /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll (Join-Path $here 'Setup.cs')
    Assert-Ok 'the installer builds' ($LASTEXITCODE -eq 0)

    $dotnet = Split-Path (Get-Command dotnet).Source
    $version = (Get-ChildItem "$dotnet\shared\Microsoft.WindowsDesktop.App" -Directory | Where-Object Name -match '^9\.0\.\d+$' | Sort-Object { [version]$_.Name } | Select-Object -Last 1).Name
    $app = Join-Path $work 'publish\HCOGPresenter\release'
    $files = @(Get-ChildItem $app -Recurse -File | Where-Object Extension -ne '.pdb' | ForEach-Object { , @($_.FullName, $_.FullName.Substring($app.Length + 1)) })
    $files += , @($stub, 'Uninstall.exe')
    foreach ($part in "host\fxr\$version", "shared\Microsoft.NETCore.App\$version", "shared\Microsoft.WindowsDesktop.App\$version") {
        $files += @(Get-ChildItem "$dotnet\$part" -Recurse -File | ForEach-Object { , @($_.FullName, ('dotnet' + $_.FullName.Substring($dotnet.TrimEnd('\').Length))) })
    }
    foreach ($n in 'LICENSE.txt', 'ThirdPartyNotices.txt') { $files += , @("$dotnet\$n", "dotnet\$n") }

    # The zip is written straight after the installer, so its offsets count from the start of the file and it opens as it is.
    Copy-Item $stub $out -Force
    $s = [IO.File]::Open($out, 'Open', 'ReadWrite')
    try {
        [void]$s.Seek(0, 'End')
        $zip = New-Object IO.Compression.ZipArchive($s, [IO.Compression.ZipArchiveMode]::Create, $true)
        foreach ($f in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f[0], $f[1].Replace('\', '/'), 'Optimal') }
        $zip.Dispose()
    } finally { $s.Dispose() }
    "Made $((Resolve-Path $out).Path), $([int]((Get-Item $out).Length / 1MB)) MB, with .NET $version"

    if ($Test) {
        $root = Join-Path $TestIn "HCOG Presenter test $PID"
        New-Item -ItemType Directory $root | Out-Null
        function Invoke-Setup($exe, $more) { (Start-Process $exe "/quiet /root `"$root`" $more" -Wait -PassThru).ExitCode }
        Assert-Ok 'it installs' ((Invoke-Setup $out) -eq 0)
        $installed = "$root\App\HCOGPresenter.exe"
        Assert-Ok 'with both shortcuts' ((Test-Path "$root\Desktop\HCOG Presenter.lnk") -and (Test-Path "$root\Start\HCOG Presenter.lnk"))
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HCOG Presenter Test'
        Assert-Ok 'and is in the list of installed apps' ((Get-ItemProperty $key).DisplayName -eq 'HCOG Presenter')

        $env:CUESCREENS_LIBRARY = "$root\Library"
        $p = Start-Process $installed -PassThru
        try {
            for ($i = 0; $i -lt 60 -and $p.MainWindowTitle -eq ''; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh() }
            Assert-Ok 'the installed app opens' ($p.MainWindowTitle -eq 'HCOG Presenter')
            $from = @($p.Modules | Where-Object ModuleName -in 'coreclr.dll', 'hostfxr.dll', 'wpfgfx_cor3.dll' | ForEach-Object FileName)
            Assert-Ok 'on the .NET that came with it' ($from.Count -eq 3 -and -not ($from | Where-Object { -not $_.StartsWith("$root\App\dotnet\") }))
            Assert-Ok 'setup leaves an open app alone' ((Invoke-Setup $out) -eq 1 -and -not $p.HasExited)
        } finally {
            Remove-Item Env:CUESCREENS_LIBRARY
            [void]$p.CloseMainWindow()
            if (-not $p.WaitForExit(10000)) { $p.Kill() }
        }
        $checks = Start-Process $installed "--selftest `"$root\checks`"" -Wait -PassThru
        Assert-Ok "its own checks pass: $(Get-Content "$root\checks\report.txt" -Tail 1)" ($checks.ExitCode -eq 0)

        # The app's own update: the installer waits for the app to close, installs and opens the new version.
        $env:CUESCREENS_LIBRARY = "$root\Library"
        $closing = Start-Process ping '-n 3 127.0.0.1' -WindowStyle Hidden -PassThru
        Set-Content "$root\App\left over.txt" 'from an older version'
        # Not -Wait: it would also wait for the app the installer opens.
        $up = Start-Process $out "/quiet /root `"$root`" /update $($closing.Id)" -PassThru
        Assert-Ok 'an update from the app waits for it to close' ($up.WaitForExit(120000) -and $up.ExitCode -eq 0 -and $closing.HasExited -and -not (Test-Path "$root\App\left over.txt"))
        $again = $null
        for ($i = 0; $i -lt 40 -and -not $again; $i++) { Start-Sleep -Milliseconds 250; $again = Get-Process HCOGPresenter -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $installed } }
        Assert-Ok 'and opens the new version' ($null -ne $again)
        Remove-Item Env:CUESCREENS_LIBRARY
        if ($again) { [void]$again.CloseMainWindow(); if (-not $again.WaitForExit(10000)) { $again.Kill() } }

        Set-Content "$root\App\left over.txt" 'from an older version'
        Assert-Ok 'it updates, leaving nothing old' ((Invoke-Setup $out) -eq 0 -and -not (Test-Path "$root\App\left over.txt") -and -not (Test-Path "$root\App.old"))
        [void](Invoke-Setup "$root\App\Uninstall.exe" '/remove')
        for ($i = 0; $i -lt 40 -and (Test-Path $key); $i++) { Start-Sleep -Milliseconds 250 }
        Assert-Ok 'it removes itself' (-not (Test-Path "$root\App") -and -not (Test-Path $key) -and -not (Get-ChildItem $root -Recurse -Filter *.lnk))
        Assert-Ok 'and keeps the library' (Test-Path "$root\Library\show.json")
    }
} finally {
    if ($key -and (Test-Path $key)) { Remove-Item $key }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    if ($root) { "The test's files are in $root" }
}
