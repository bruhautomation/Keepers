# Builds Keepers.exe with the C# compiler that ships with Windows. Nothing to install.
param([switch]$Test)
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'System.dll','System.Core.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\UIAutomationProvider.dll','WPF\UIAutomationTypes.dll' | ForEach-Object { "/r:$fx\$_" }
$out = if ($Test) { "$PSScriptRoot\test\KeepersTest.exe" } else { "$PSScriptRoot\Keepers.exe" }
$src = @(Get-ChildItem "$PSScriptRoot\src\*.cs" | ForEach-Object FullName)
$kind = @('/target:winexe', '/main:Keepers.Program')
if ($Test) { $src += "$PSScriptRoot\test\Tests.cs"; $kind = @('/target:exe', '/main:Keepers.Tests') }
& "$fx\csc.exe" /nologo /optimize+ /unsafe /platform:x64 $kind "/out:$out" "/win32manifest:$PSScriptRoot\src\app.manifest" "/win32icon:$PSScriptRoot\src\keepers.ico" $refs $src
if ($LASTEXITCODE -eq 0) { "Built $out ($([math]::Round((Get-Item $out).Length / 1KB)) KB)" }
exit $LASTEXITCODE
