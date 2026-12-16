#Requires -Version 5.1
# Registers, for the current user only (HKCU, no admin rights):
#  - the classic-Outlook COM add-in that adds "Copy Link" to a mail's context menu,
#  - the anchor: URL scheme, so that a click on an anchor://outlook/... link
#    (in ContextSwitcher, a browser, a note) runs `ankd outlook-open`.
# Called by install.ps1 and install-chrome.ps1 after ankd.exe is in place.
# [impl->req~ank.outlook.copy-link~3]
# [impl->req~ank.outlook.url-scheme~1]
param(
    [Parameter(Mandatory)] [string] $InstDir
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ProgId   = 'AnchorHub.OutlookAddin'
$Clsid    = '{2B286A86-C23A-4457-93F2-7D15D478FC0D}'   # [Guid] of Connect.cs
$AddinDir = Join-Path $InstDir 'outlook-addin'
$Dll      = Join-Path $AddinDir "$ProgId.dll"

Write-Host 'Building the Outlook add-in...'
$proj = Join-Path $PSScriptRoot "..\hub\$ProgId\$ProgId.csproj"
$out  = Join-Path $PSScriptRoot 'bin\outlook-addin'
dotnet build $proj -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet build of the Outlook add-in failed' }

# A running Outlook holds the loaded DLL: it cannot be overwritten, but renamed.
# Outlook keeps the renamed one until it restarts; the next install deletes it.
New-Item -ItemType Directory -Force -Path $AddinDir | Out-Null
$built = Join-Path $out "$ProgId.dll"
$same  = (Test-Path $Dll) -and ((Get-FileHash $built).Hash -eq (Get-FileHash $Dll).Hash)
if (-not $same) {
    Get-ChildItem $AddinDir -Filter "$ProgId.*.old" | Remove-Item -Force -ErrorAction SilentlyContinue
    if (Test-Path $Dll) { Move-Item $Dll (Join-Path $AddinDir "$ProgId.$([guid]::NewGuid()).old") }
    Copy-Item $built $Dll
}

Write-Host 'Registering the Outlook add-in in HKCU...'
$classes  = 'HKCU:\Software\Classes'
$assembly = [Reflection.AssemblyName]::GetAssemblyName($Dll).FullName
New-Item -Path "$classes\$ProgId\CLSID" -Force | Out-Null
Set-ItemProperty "$classes\$ProgId" -Name '(Default)' -Value $ProgId
Set-ItemProperty "$classes\$ProgId\CLSID" -Name '(Default)' -Value $Clsid
$clsKey = "$classes\CLSID\$Clsid"
New-Item -Path "$clsKey\InprocServer32" -Force | Out-Null
New-Item -Path "$clsKey\ProgId" -Force | Out-Null
New-Item -Path "$clsKey\Implemented Categories\{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}" -Force | Out-Null
Set-ItemProperty $clsKey -Name '(Default)' -Value "$ProgId.Connect"
Set-ItemProperty "$clsKey\ProgId" -Name '(Default)' -Value $ProgId
$inproc = "$clsKey\InprocServer32"
Set-ItemProperty $inproc -Name '(Default)'      -Value 'mscoree.dll'
Set-ItemProperty $inproc -Name 'ThreadingModel' -Value 'Both'
Set-ItemProperty $inproc -Name 'Class'          -Value "$ProgId.Connect"
Set-ItemProperty $inproc -Name 'Assembly'       -Value $assembly
Set-ItemProperty $inproc -Name 'RuntimeVersion' -Value 'v4.0.30319'
Set-ItemProperty $inproc -Name 'CodeBase'       -Value ([Uri]$Dll).AbsoluteUri

$addinKey = "HKCU:\Software\Microsoft\Office\Outlook\Addins\$ProgId"
New-Item -Path $addinKey -Force | Out-Null
Set-ItemProperty $addinKey -Name 'FriendlyName' -Value 'AnchorHub'
Set-ItemProperty $addinKey -Name 'Description'  -Value 'Copy Link for Outlook items (anchor://outlook/...)'
# 3 = load at startup; Outlook lowers it to 2 after a crash, so set it again.
Set-ItemProperty $addinKey -Name 'LoadBehavior' -Value 3 -Type DWord
# Keep Outlook from disabling the add-in for loading the CLR "slowly".
$resiliency = 'HKCU:\Software\Microsoft\Office\16.0\Outlook\Resiliency\DoNotDisableAddinList'
New-Item -Path $resiliency -Force | Out-Null
Set-ItemProperty $resiliency -Name $ProgId -Value 1 -Type DWord

Write-Host 'Registering the anchor: URL scheme...'
# conhost --headless runs the console exe without opening a console or terminal window.
$scheme = "$classes\anchor"
New-Item -Path "$scheme\shell\open\command" -Force | Out-Null
Set-ItemProperty $scheme -Name '(Default)'    -Value 'URL:AnchorHub anchor'
Set-ItemProperty $scheme -Name 'URL Protocol' -Value ''
Set-ItemProperty "$scheme\shell\open\command" -Name '(Default)' `
    -Value "conhost.exe --headless `"$InstDir\ankd.exe`" outlook-open `"%1`""

Write-Host 'Outlook: restart Outlook once to get "Copy Link" in the context menu of a mail or a folder.'
