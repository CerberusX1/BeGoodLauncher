# builds BeGoodLauncher.exe (setup + launcher) with the C# compiler that comes with Windows (nothing to install)
$h=$PSScriptRoot; $f="C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Build = (Get-Date).ToUniversalTime().ToString("yyyyMMddHHmm")      # the launcher's own version: newer ones replace older ones (self-update)
$Build | Set-Content "$h\launcher_build.txt" -NoNewline
$ico = @("$h\launcher.ico", "$h\..\..\Build\Windows\Application.ico") | ? { Test-Path $_ } | select -First 1
$v = (Get-Content "$h\launcher_version.txt" -Raw).Trim()      # the version players see: small fixes 2.0.1, new features 2.1.0; every published launcher gets a new one
$c=@{}; Get-Content "$h\launcher_config.txt" | ? { $_ -match '^\s*(\w+)\s*=\s*(.*)$' } | % { $c[$matches[1]]=$matches[2].Trim() }
@"
[assembly: System.Reflection.AssemblyVersion("$v.0")] [assembly: System.Reflection.AssemblyFileVersion("$v.0")]
static class LauncherConfig { public const string Version = "$v"; public const string VersionUrl = "$($c.VersionUrl)"; public const string PackUrl = "$($c.PackUrl)"; public const long Build = $Build; }
"@ | Set-Content "$h\Config.cs" -Encoding UTF8
& "$f\csc.exe" /nologo /target:winexe /optimize+ /out:"$h\BeGoodLauncher.exe" /win32icon:"$ico" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:"$f\System.IO.Compression.FileSystem.dll" "$h\BeGoodLauncher.cs" "$h\GraphicsOptions.cs" "$h\LauncherDelta.cs" "$h\DeltaCore.cs" "$h\Config.cs"
$code = $LASTEXITCODE; "csc exit $code  launcher V$v build $Build"
exit $code
