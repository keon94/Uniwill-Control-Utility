<#
.SYNOPSIS
    Installs a packed release silently and checks what landed. For a throwaway machine
    (the release workflow's runner), not for a machine you use.
#>
param([Parameter(Mandatory)][ValidateSet('msi', 'exe')][string]$Kind)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content "$root\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$installer = (Get-ChildItem "$root\Releases" -Filter "*.$Kind" | Select-Object -First 1).FullName
$log = Join-Path $env:TEMP 'ucu-install.log'

$command, $arguments = switch ($Kind) {
    'msi' { 'msiexec.exe', "/i `"$installer`" /qn /norestart /l*v `"$log`"" }
    'exe' { $installer, '--silent' }
}

# Setup.exe's other half: it has to bring the .NET 10 Desktop Runtime itself.
$runtimes = "$env:ProgramFiles\dotnet\shared\Microsoft.WindowsDesktop.App"
if ($Kind -eq 'exe') {
    # Uninstalled, not deleted: Microsoft's installer skips what Windows Installer still lists.
    Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*, HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\* |
        Where-Object { $_.PSChildName -like '{*}' -and $_.WindowsInstaller -eq 1 -and $_.DisplayName -like 'Microsoft Windows Desktop Runtime - 10.*(x64)' } |
        ForEach-Object {
            Write-Host "Removing $($_.DisplayName)"
            Start-Process msiexec.exe "/x $($_.PSChildName) /qn /norestart IGNOREDEPENDENCIES=ALL" -Wait
        }
    if (Test-Path "$runtimes\10.*") { throw 'The runner still has the .NET 10 Desktop Runtime, so this would not test Setup.exe' }
}

$process = Start-Process $command -ArgumentList $arguments -PassThru
if (-not $process.WaitForExit(300000)) { $process.Kill($true); Write-Host 'Timed out' }

$places = @($env:ProgramFiles, $env:LOCALAPPDATA) | ForEach-Object { Join-Path $_ 'Uniwill-Control-Utility' }
$app = Get-ChildItem $places -Recurse -Filter 'Uniwill Control Utility.exe' -ErrorAction Ignore |
    Where-Object { $_.Directory.Name -eq 'current' } | Select-Object -First 1
$engine = Get-CimInstance Win32_Service -Filter "Name='UCUEngine'"
Write-Host "exit $($process.ExitCode); runtime: $((Get-ChildItem "$runtimes\10.*" -ErrorAction Ignore).Name); app: $($app.FullName) $($app.VersionInfo.FileVersion); engine: $($engine.PathName) $($engine.State)"

$expected = Join-Path $env:ProgramFiles 'Uniwill-Control-Utility\current\Uniwill Control Utility.exe'
$ok = $process.ExitCode -eq 0 -and $app.FullName -eq $expected -and
    (Test-Path "$runtimes\10.*") -and $app.VersionInfo.FileVersion -like "$version*" -and $engine.PathName -like '*Uniwill-Control-Utility\current\Service\*'
if (-not $ok) {
    if (Test-Path $log) { Get-Content $log -Tail 80 }
    throw "The $Kind installer did not install UCU $version with its engine service"
}
