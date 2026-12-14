[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $fx 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)){throw 'Windows x64 with .NET Framework 4.8 is required.'}
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Xaml.dll','System.Windows.Forms.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/warn:4','/warnaserror+')
foreach ($r in $refs) { $flags+='/reference:'+(Join-Path $fx $r) }
$flags+='/win32icon:'+(Join-Path $root 'assets\CollectionShelf.ico')
$flags+='/resource:'+(Join-Path $root 'assets\CollectionShelf.ico')+',CollectionShelf.ico'
$flags+='/resource:'+(Join-Path $root 'src\Window.xaml')+',Window.xaml'
$source=Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' | Sort-Object Name | Select-Object -ExpandProperty FullName
$dist=Join-Path $root 'dist'
[void][IO.Directory]::CreateDirectory($dist)
$exe=Join-Path $dist 'CollectionShelf.exe'
& $compiler @flags /target:winexe "/out:$exe" @source
if($LASTEXITCODE -ne 0){throw "Compilation failed."}
if($Test){
    $checks=Join-Path $dist 'Checks.exe'
    & $compiler @flags /target:exe /main:CollectionShelf.Checks "/out:$checks" @source (Join-Path $root 'tests\Checks.cs')
    if($LASTEXITCODE -ne 0){throw 'Test build failed.'}
    & $checks
    if($LASTEXITCODE -ne 0){throw 'Tests failed.'}
}
Write-Output "Built $exe"
