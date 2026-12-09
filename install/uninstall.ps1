#Requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$HostName  = "io.github.contextswitcher.anchorhub"
$RegPath   = "HKCU:\SOFTWARE\Mozilla\NativeMessagingHosts\$HostName"
$InstDir   = "$env:LOCALAPPDATA\Programs\AnchorHub"
$Manifest  = "$env:APPDATA\AnchorHub\$HostName.json"
$Token     = "$env:APPDATA\AnchorHub\fulltext.token"
$Discovery = "$env:APPDATA\JabRef\fulltext-providers\anchorhub.json"

if (Test-Path $RegPath)   { Remove-Item $RegPath   -Recurse -Force }
if (Test-Path $Manifest)  { Remove-Item $Manifest  -Force }
if (Test-Path $Token)     { Remove-Item $Token     -Force }
if (Test-Path $Discovery) { Remove-Item $Discovery -Force }
# Outlook add-in and anchor: URL scheme (install-outlook.ps1).
foreach ($key in @(
    'HKCU:\Software\Microsoft\Office\Outlook\Addins\AnchorHub.OutlookAddin',
    'HKCU:\Software\Classes\AnchorHub.OutlookAddin',
    'HKCU:\Software\Classes\CLSID\{2B286A86-C23A-4457-93F2-7D15D478FC0D}',
    'HKCU:\Software\Classes\anchor')) {
    if (Test-Path $key) { Remove-Item $key -Recurse -Force }
}
Remove-ItemProperty 'HKCU:\Software\Microsoft\Office\16.0\Outlook\Resiliency\DoNotDisableAddinList' `
    -Name 'AnchorHub.OutlookAddin' -ErrorAction SilentlyContinue

if (Test-Path $InstDir) {
    try { Remove-Item $InstDir -Recurse -Force }
    catch { Write-Warning "A running Outlook holds the add-in DLL; close Outlook and delete $InstDir ($_)." }
}

Write-Host "Uninstalled."
