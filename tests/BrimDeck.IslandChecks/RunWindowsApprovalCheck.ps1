param([Parameter(Mandatory = $true)][string]$Dotnet, [string]$SenderRoot)
$ErrorActionPreference = 'Stop'
$testRoot = $PSScriptRoot
$repo = (Resolve-Path -LiteralPath (Join-Path $testRoot '../..')).Path
if (!$SenderRoot) { $SenderRoot = $repo }
$parent = Join-Path $testRoot 'obj'
$scratch = Join-Path $parent ('approval-cli-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($scratch)
try {
    $source = Get-Content -Raw -LiteralPath (Join-Path $SenderRoot 'src/BrimDeck.Notify/Program.cs')
    $original = 'internal static string PipeName\(\)\s*=> NoticeProtocol\.PipeName\([^;]+\);'
    if ([regex]::Matches($source, $original).Count -ne 1) { throw 'Could not identify the CLI pipe name function.' }
    $replacement = @'
internal static string PipeName() =>
        Environment.GetEnvironmentVariable("BRIMDECK_TEST_PIPE") is { } name
            && name.StartsWith("BrimDeck-Codex-Test-", StringComparison.Ordinal)
            ? name : throw new InvalidOperationException("The test CLI requires its private pipe.");
'@
    [regex]::Replace($source, $original, $replacement) | Set-Content -LiteralPath (Join-Path $scratch 'Program.cs') -Encoding UTF8
    $protocol = [Security.SecurityElement]::Escape((Resolve-Path -LiteralPath (Join-Path $SenderRoot 'src/BrimDeck.Protocol/BrimDeck.Protocol.csproj')).Path)
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <AssemblyName>brim</AssemblyName>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PlatformTarget>x64</PlatformTarget>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$protocol" /></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $scratch 'CliFixture.csproj') -Encoding UTF8

    $terms = @('-c', 'Release', '--disable-build-servers', '-p:NuGetAudit=false', '-warnaserror')
    & $Dotnet build (Join-Path $scratch 'CliFixture.csproj') @terms
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & $Dotnet build (Join-Path $testRoot 'BrimDeck.IslandChecks.csproj') @terms
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $checks = Get-ChildItem -LiteralPath (Join-Path $testRoot 'bin') -Recurse -Filter BrimDeck.FxPreview.dll |
        Where-Object FullName -Like '*Release*' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!$checks) { throw 'The built IslandChecks entry point was not found.' }
    & $Dotnet $checks.FullName codex-approval-windows $Dotnet (Join-Path $scratch 'bin/Release/net10.0-windows/brim.dll')
    exit $LASTEXITCODE
}
finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    $owned = (Resolve-Path -LiteralPath $parent).Path + [IO.Path]::DirectorySeparatorChar
    if ($resolved.StartsWith($owned, [StringComparison]::OrdinalIgnoreCase)) { Remove-Item -Recurse -LiteralPath $resolved }
}
