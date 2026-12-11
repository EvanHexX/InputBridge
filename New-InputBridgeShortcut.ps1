[CmdletBinding()]
param(
    [ValidateSet('next', 'HDMI_1', 'HDMI_2', 'HDMI_3', 'HDMI_4')]
    [string]$Target = 'next',

    [string]$Hotkey,

    [string]$ExecutablePath = (Join-Path $PSScriptRoot 'InputBridge.exe'),

    [string]$Destination = [Environment]::GetFolderPath('DesktopDirectory')
)

$ErrorActionPreference = 'Stop'
$executable = Get-Item -LiteralPath $ExecutablePath
if ($executable.PSIsContainer -or $executable.Extension -ne '.exe') {
    throw 'ExecutablePath must point to the InputBridge Windows executable.'
}

$destinationFolder = Get-Item -LiteralPath $Destination
if (-not $destinationFolder.PSIsContainer) {
    throw 'Destination must be an existing folder.'
}

$isNext = $Target -eq 'next'
$switchTarget = if ($isNext) { 'next' } else { $Target.ToUpperInvariant() }
$description = if ($isNext) { 'Next connected HDMI' } else { $switchTarget.Replace('_', ' ') }
if (-not $Hotkey) {
    $Hotkey = if ($isNext) { 'CTRL+ALT+F9' } else { 'CTRL+ALT+' + $switchTarget[-1] }
}

$shell = New-Object -ComObject WScript.Shell
$linkPath = Join-Path $destinationFolder.FullName "InputBridge - $description.lnk"
$shortcut = $shell.CreateShortcut($linkPath)
$shortcut.TargetPath = $executable.FullName
$shortcut.WorkingDirectory = $executable.DirectoryName
$shortcut.Arguments = "--switch $switchTarget"
$shortcut.Description = "InputBridge - $description"
$shortcut.Hotkey = $Hotkey
$shortcut.WindowStyle = 7
$shortcut.Save()
Write-Output $linkPath
