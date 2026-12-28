param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$build = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $build | Out-Null
$sources = (Get-ChildItem "$PSScriptRoot\src\*.cs").FullName
$options = @('/nologo', '/optimize+', '/platform:x64', '/warn:4', '/warnaserror+', '/reference:System.Web.Extensions.dll')
& $compiler @options /target:winexe "/out:$build\InputSplice.exe" @sources
if ($LASTEXITCODE) { throw 'Build failed' }
if ($Test) {
    & $compiler @options /target:exe /main:InputSplice.Tests "/out:$build\Tests.exe" @sources "$PSScriptRoot\tests\Tests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$build\Tests.exe" "$build\test-output"
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
