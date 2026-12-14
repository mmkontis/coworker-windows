# Package a clean, self-contained x64 publish directory. No signing keys are used here.
[CmdletBinding(DefaultParameterSetName='Store')]
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][string]$OutputDir,
    [Parameter(Mandatory, ParameterSetName='Test')][switch]$TestIdentity,
    [Parameter(Mandatory, ParameterSetName='Store')][string]$Name,
    [Parameter(Mandatory, ParameterSetName='Store')][string]$Publisher,
    [Parameter(Mandatory, ParameterSetName='Store')][string]$PublisherDisplayName
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$PublishDir = (Resolve-Path $PublishDir).Path
$exe = Get-Item (Join-Path $PublishDir 'Coworker.exe')
$info = $exe.VersionInfo
$version = '{0}.{1}.{2}.0' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart
if ($info.FileMajorPart -lt 1) { throw 'Expected a versioned Coworker executable.' }
if ($TestIdentity) { $label = 'PackagingTest' } else { $label = 'Store' }
$OutputDir = [IO.Directory]::CreateDirectory($OutputDir).FullName
$destination = Join-Path $OutputDir "Coworker-$label-$version-x64.msix"
if (Test-Path $destination) { throw "Output already exists at $destination" }
$kits = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin'
$tool = Get-ChildItem "$kits\10.*\x64\makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$tool) { throw 'Install Windows SDK 10.0.26100 or later.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$layout = Join-Path $work 'package'
try {
    [void][IO.Directory]::CreateDirectory($layout)
    Copy-Item (Join-Path $PublishDir '*') -Recurse -Destination $layout -Exclude '*.pdb'
    [xml]$manifest = Get-Content -Raw (Join-Path $PSScriptRoot 'AppxManifest.xml')
    $identity = $manifest.Package.Identity
    $identity.SetAttribute('Version',$version)
    if (!$TestIdentity) {
        if ($Name -eq $identity.GetAttribute('Name') -or $Publisher -eq $identity.Publisher) { throw 'Test identity in a Store build.' }
        $identity.SetAttribute('Name',$Name)
        $identity.SetAttribute('Publisher',$Publisher)
        $manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
    }
    $manifest.Save((Join-Path $layout 'AppxManifest.xml'))
    Add-Type -AssemblyName System.Drawing
    $assets = Join-Path $layout 'Assets'
    $icon = [Drawing.Image]::FromFile((Join-Path $assets 'coworker-icon.png'))
    function Write-Logo([string]$File, [int]$Width, [int]$Height) {
        $bitmap = [Drawing.Bitmap]::new($Width,$Height)
        $canvas = [Drawing.Graphics]::FromImage($bitmap)
        try {
            $canvas.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $size = [Math]::Min($Width,$Height)
            $canvas.DrawImage($icon, [int](($Width-$size)/2), [int](($Height-$size)/2), $size, $size)
            $bitmap.Save((Join-Path $assets "$File.png"), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $canvas.Dispose(); $bitmap.Dispose() }
    }
    try {
        Write-Logo StoreLogo 50 50
        Write-Logo Square44x44Logo 44 44
        Write-Logo Square150x150Logo 150 150
        Write-Logo Wide310x150Logo 310 150
        Write-Logo SplashScreen 620 300
        foreach ($n in 16,24,32,48,256) { Write-Logo "Square44x44Logo.targetsize-$($n)_altform-unplated" $n $n }
    } finally { $icon.Dispose() }

    $output = Join-Path $work 'app.msix'
    & $tool.FullName pack /d $layout /p $output /o
    if ($LASTEXITCODE -ne 0) { throw 'MakeAppx rejected the package.' }
    $unpacked = Join-Path $work 'unpacked'
    & $tool.FullName unpack /p $output /d $unpacked /o
    if ($LASTEXITCODE -ne 0) { throw 'MakeAppx could not reopen the package.' }
    [xml]$roundTrip = Get-Content -Raw (Join-Path $unpacked 'AppxManifest.xml')
    foreach ($attribute in 'Name','Publisher','Version','ProcessorArchitecture') {
        if ($roundTrip.Package.Identity.GetAttribute($attribute) -cne $identity.GetAttribute($attribute)) { throw "Wrong $attribute" }
    }
    foreach ($file in 'Coworker.exe','Coworker.dll','resources.pri','Assets\StoreLogo.png') {
        if ((Get-FileHash (Join-Path $layout $file)).Hash -ne (Get-FileHash (Join-Path $unpacked $file)).Hash) { throw "Bad $file" }
    }
    Move-Item $output $destination
    $hash = (Get-FileHash $destination -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($destination))" | Set-Content -Encoding ascii "$destination.sha256"
    Write-Output "Validated $destination"
} finally {
    if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
