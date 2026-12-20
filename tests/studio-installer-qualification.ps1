param(
    [Parameter(Mandatory=$true)][string]$QualificationRoot,
    [Parameter(Mandatory=$true)][ValidateSet('Installed','Removed')][string]$Phase,
    [switch]$DesktopExpected
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $QualificationRoot).Path
$installed = Join-Path $root 'installed'
$data = Join-Path $env:LOCALAPPDATA 'OpenDarkAI Studio'
$backup = Join-Path $root 'user-data-preservation'
$payload = Join-Path $root 'payload'
$appId = '{9E95B524-370D-4A9A-95C8-BE6DDF4F2710}_is1'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\' + $appId
$machineKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\' + $appId
$startShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'OpenDarkAI Studio.lnk'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'OpenDarkAI Studio.lnk'

function Require($Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
    Write-Output "PASS $Message"
}

# The original desktop shortcut must be backed up outside the installation before
# the qualification. These checks never write to the user's data or shortcuts.
Require (!(Test-Path -LiteralPath $machineKey)) 'No per-machine uninstall entry'
if ($Phase -eq 'Installed') {
    $entry = Get-ItemProperty -LiteralPath $key
    Require ($entry.DisplayName -eq 'OpenDarkAI Studio' -and $entry.DisplayVersion -eq '1.0.0') 'Per-user Installed Apps entry'
    Require ($entry.InstallLocation.TrimEnd('\') -eq $installed) 'Selected installation directory retained'
    $applications = @(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' |
        Where-Object DisplayName -eq 'OpenDarkAI Studio')
    Require ($applications.Count -eq 1) 'Exactly one per-user installation'
    $expectedExe = Join-Path $installed 'OpenDarkAI.Studio.exe'
    $shell = New-Object -ComObject WScript.Shell
    Require ((Test-Path -LiteralPath $startShortcut) -and $shell.CreateShortcut($startShortcut).TargetPath -eq $expectedExe) 'Start menu shortcut target'
    if ($DesktopExpected) {
        Require ((Test-Path -LiteralPath $desktopShortcut) -and $shell.CreateShortcut($desktopShortcut).TargetPath -eq $expectedExe) 'Optional desktop shortcut target'
    } else {
        Require (!(Test-Path -LiteralPath $desktopShortcut)) 'No desktop shortcut when option is disabled'
    }
    $files = @(Get-ChildItem -LiteralPath $payload -File -Recurse)
    Require ($files.Count -gt 0) 'Portable payload available'
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($payload.Length + 1)
        $target = Join-Path $installed $relative
        if (!(Test-Path -LiteralPath $target) -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash) {
            throw "Installed file differs: $relative"
        }
    }
    Write-Output "PASS $($files.Count) installed files match the portable release"
} else {
    Require (!(Test-Path -LiteralPath $key)) 'Per-user uninstall entry removed'
    Require (!(Test-Path -LiteralPath (Join-Path $installed 'OpenDarkAI.Studio.exe'))) 'Installed executable removed'
    Require (!(Test-Path -LiteralPath $startShortcut)) 'Start menu shortcut removed'
    Require (!(Test-Path -LiteralPath $desktopShortcut)) 'Qualification desktop shortcut removed'
}

$originals = @(Get-ChildItem -LiteralPath $backup -File)
foreach ($file in $originals) {
    $target = Join-Path $data $file.Name
    if (!(Test-Path -LiteralPath $target) -or
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash) {
        throw "User data changed: $($file.Name)"
    }
}
Write-Output "PASS $($originals.Count) original user data files preserved byte-for-byte"
