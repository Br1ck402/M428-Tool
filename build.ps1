$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out  = Join-Path $root 'out'
if (-not (Test-Path $out)) { New-Item -ItemType Directory -Path $out | Out-Null }

$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $net 'csc.exe'
$wm  = 'C:\Windows\System32\WinMetadata'
$ico = Join-Path $root 'app.ico'
$exe = Join-Path $out 'M428Tool.exe'

$refs = @(
  "$net\System.Runtime.dll",
  "$net\System.Runtime.WindowsRuntime.dll",
  "$net\System.Drawing.dll",
  "$net\System.Windows.Forms.dll",
  "$net\System.Web.Extensions.dll",
  "$net\System.Xml.Linq.dll",
  "$wm\Windows.Foundation.winmd",
  "$wm\Windows.Media.winmd",
  "$wm\Windows.Globalization.winmd",
  "$wm\Windows.Graphics.winmd",
  "$wm\Windows.Storage.winmd",
  "$wm\Windows.Security.winmd"
)

$argsList = @('/nologo', '/target:winexe', "/out:$exe", '/optimize+', '/platform:x64')
if (Test-Path $ico) { $argsList += "/win32icon:$ico" }
foreach ($r in $refs) { $argsList += "/reference:$r" }
$argsList += (Join-Path $root 'Program.cs')

& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw "Компиляция не удалась (код $LASTEXITCODE)" }
"Собрано: $exe ($([math]::Round((Get-Item $exe).Length / 1KB)) КБ)"
