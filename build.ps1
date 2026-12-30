param(
    [Parameter(Mandatory)] [string] $GameFolder,
    [string] $UnityData = 'C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Data',
    [string] $Output = "$PSScriptRoot\Builds",
    [switch] $Test,
    [switch] $BuildProbe,
    [switch] $BuildOnly,
    [string] $LoaderBase
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$interop = Join-Path $game 'BepInEx\interop'
if (!(Test-Path -LiteralPath "$interop\vhs.dll")) {
    throw 'Start Invokyr once with BepInEx 6 IL2CPP to generate BepInEx\interop\vhs.dll.'
}
$dotnet = Join-Path $UnityData 'NetCoreRuntime\dotnet.exe'
$compiler = Join-Path $UnityData 'DotNetSdkRoslyn\csc.dll'
$folder = (New-Item -ItemType Directory -Force -Path $Output).FullName
$mod = Join-Path $PSScriptRoot 'Mod'
$sources = @(Get-ChildItem -LiteralPath $mod -File -Filter '*.cs' | Sort-Object Name | Select-Object -ExpandProperty FullName)
$sources += @(Get-ChildItem -LiteralPath "$PSScriptRoot\ToyboxUtilities" -File -Filter '*.cs' | Sort-Object Name | Select-Object -ExpandProperty FullName)
$testFiles = @(Get-ChildItem -LiteralPath "$PSScriptRoot\Tests" -File -Filter '*.cs' | Sort-Object Name | Select-Object -ExpandProperty FullName)
$ini = Join-Path $PSScriptRoot 'Defaults\invokyr-henrys-toybox.ini'
$doc = Join-Path $PSScriptRoot 'README.md'
$dll = Join-Path $folder 'invokyr-henrys-toybox.dll'
$options = @('/nologo', '/target:library', '/langversion:9', '/nostdlib+', '/optimize+', '/deterministic', '/warnaserror')
$runtime = @('System.Private.CoreLib', 'netstandard', 'System.Runtime', 'System.Collections', 'System.Memory',
    'System.Console', 'System.IO.FileSystem', 'System.Linq', 'System.Reflection', 'System.Threading',
    'System.Runtime.InteropServices', 'System.Text.Encoding.Extensions', 'System.Text.Json', 'System.Text.Encodings.Web',
    'System.Security.Cryptography.Algorithms', 'System.Security.Cryptography.Primitives', 'System.IO.Compression', 'System.IO.Compression.ZipFile') |
    ForEach-Object { "/reference:$game\dotnet\$_.dll" }
$refs = @('BepInEx.Core', 'BepInEx.Unity.IL2CPP', 'BepInEx.Unity.Common', 'Il2CppInterop.Common',
    'Il2CppInterop.Runtime', '0Harmony', 'Mono.Cecil', 'SemanticVersioning', 'MonoMod.RuntimeDetour') |
    ForEach-Object { "/reference:$game\BepInEx\core\$_.dll" }
$refs += @('Il2Cppmscorlib', 'Il2CppSystem', 'Il2CppSystem.Core', 'UnityEngine.CoreModule', 'UnityEngine.AnimationModule',
    'UnityEngine.AIModule', 'UnityEngine.PhysicsModule', 'Unity.Behavior', 'Unity.Behavior.SerializableGUID',
    'UnityEngine.UI', 'UnityEngine.UIModule', 'Unity.TextMeshPro', 'I2', 'kcp2k', 'Mirror.Transports',
    'EnhancedFramework.Core', 'EnhancedEditor', 'Mirror', 'GDWSerializarion', 'vhs') | ForEach-Object { "/reference:$interop\$_.dll" }
& $dotnet $compiler @options "/out:$dll" @runtime @refs "/resource:$ini,invokyr-henrys-toybox.ini" @sources
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }

if ($Test -or $BuildProbe) {
    $tests = (New-Item -ItemType Directory -Force -Path "$folder\Tests").FullName
}
if ($Test) {
    $testDll = Join-Path $tests 'invokyr-henrys-toybox.Tests.dll'
    $managed = @("$mod\Settings.cs", "$mod\Draws.cs", "$mod\CheckpointStore.cs", "$PSScriptRoot\ToyboxUtilities\IniFile.cs")
    $managed += @($testFiles | Where-Object { $_ -like '*Tests.cs' })
    & $dotnet $compiler @options /target:exe "/out:$testDll" @runtime "/resource:$ini,invokyr-henrys-toybox.ini" @managed
    if ($LASTEXITCODE -ne 0) { throw 'Managed test build failed.' }
    $config = '{"runtimeOptions":{"tfm":"net6.0","framework":{"name":"Microsoft.NETCore.App","version":"6.0.0"}}}'
    Set-Content -LiteralPath "$tests\invokyr-henrys-toybox.Tests.runtimeconfig.json" -Value $config -Encoding ascii
    & $dotnet $testDll $ini $doc
    if ($LASTEXITCODE -ne 0) { throw 'Managed tests failed.' }
}
if ($BuildProbe) {
    # Keep both QA assemblies outside the distribution. The event probe also runs without the mod.
    $checkpointProbe = Join-Path $PSScriptRoot 'Tests\CheckpointProbe.cs'
    $probes = @($testFiles | Where-Object { $_ -like '*Probe.cs' -and $_ -ne $checkpointProbe })
    & $dotnet $compiler @options "/out:$tests\invokyr-henrys-toybox.Probe.dll" @runtime @refs "/reference:$interop\DOTween.dll" "/reference:$dll" @probes
    if ($LASTEXITCODE -ne 0) { throw 'QA probe build failed.' }
    & $dotnet $compiler @options "/out:$tests\invokyr-henrys-toybox.EventProbe.dll" @runtime @refs $checkpointProbe
    if ($LASTEXITCODE -ne 0) { throw 'Event probe build failed.' }
}
Write-Output "Built $dll"
if ($BuildOnly) { return }

$version = [System.Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
$license = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'LICENSE')).Path
$guide = Join-Path $folder 'invokyr-henrys-toybox.md'
$readme = [IO.File]::ReadAllText($doc)
foreach ($path in 'BUILD.md', 'Defaults/') {
    $readme = $readme.Replace("]($path", "](source/$path")
}
[IO.File]::WriteAllText($guide, $readme)
$files = [ordered]@{
    'LICENSE' = $license
    'BepInEx/plugins/invokyr-henrys-toybox.dll' = $dll
    'BepInEx/config/invokyr-henrys-toybox.ini' = $ini
    'invokyr-henrys-toybox.md' = $guide
}
foreach ($file in $sources + $testFiles + @($PSCommandPath, $license, $doc, $ini, "$PSScriptRoot\BUILD.md", "$PSScriptRoot\.gitattributes", "$PSScriptRoot\.gitignore")) {
    $relative = [System.IO.Path]::GetRelativePath($PSScriptRoot, $file).Replace('\', '/')
    $files.Add("source/$relative", $file)
}

# Hash entry paths and uncompressed bytes in ordinal order, ignoring ZIP timestamps.
function Get-DistributionHash([IO.Compression.ZipArchiveEntry[]] $entries) {
    $byName = @{}
    foreach ($entry in $entries) { $byName.Add($entry.FullName, $entry) }
    $names = [string[]]$byName.Keys
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $manifest = [Text.StringBuilder]::new()
    foreach ($name in $names) {
        $stream = $byName[$name].Open()
        try { $hash = (Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash }
        finally { $stream.Dispose() }
        [void]$manifest.Append($hash).Append(' ').Append($name).Append([char]10)
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($manifest.ToString())
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}

function Copy-VerifiedLoader([IO.Compression.ZipArchive] $destination) {
    $base = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $LoaderBase).Path)
    try {
        # Pin the complete loader shared by both mods, including source and license notices.
        # Ignore the old plugin, source and guide. Never collect files from the live game.
        $entries = @($base.Entries | Where-Object {
            $_.FullName -match '^(dotnet/|BepInEx/core/)' -or $_.FullName -in @(
                'BepInEx/', 'BepInEx/patchers/', 'BepInEx/plugins/', 'winhttp.dll',
                'doorstop_config.ini', 'changelog.txt', '.doorstop_version', 'BepInEx/config/BepInEx.cfg',
                'BepInEx/BepInEx-LICENSE.txt', 'BepInEx/Loader-source.txt')
        })
        if ((Get-DistributionHash $entries) -ne '4F5E2D6BC5AFCDA2CCF285668F5AC49816F54F323EBDA38444B4BD9BAFEE6FBE') {
            throw 'Loader files do not match the Win64 release with BepInEx 6.0.0-be.794.'
        }
        foreach ($entry in $entries) {
            if ($entry.FullName.Contains('..') -or $entry.FullName.Contains('\') -or $entry.FullName.Contains(':')) { throw 'Unsafe loader path.' }
            $inputStream = $entry.Open()
            $outputStream = $destination.CreateEntry($entry.FullName).Open()
            try { $inputStream.CopyTo($outputStream) }
            finally { $outputStream.Dispose(); $inputStream.Dispose() }
        }
    }
    finally { $base.Dispose() }
}

function Write-ToyboxDistribution([string] $kind) {
    $target = Join-Path $folder "invokyr-henrys-toybox-$version-$kind.zip"
    $temporary = Join-Path $folder ([guid]::NewGuid().ToString('N') + '.zip')
    try {
        $zip = [IO.Compression.ZipFile]::Open($temporary, 'Create')
        try {
            if ($kind -eq 'Win64') { Copy-VerifiedLoader $zip }
            foreach ($name in $files.Keys) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $files[$name], $name) | Out-Null
            }
        }
        finally { $zip.Dispose() }
        if (Test-Path -LiteralPath $target) {
            $prior = [IO.Compression.ZipFile]::OpenRead($target)
            $next = [IO.Compression.ZipFile]::OpenRead($temporary)
            try {
                if ((Get-DistributionHash $prior.Entries) -ne (Get-DistributionHash $next.Entries)) {
                    throw "Release $version already exists with different contents. Increase Version in Mod/HenrysToybox.cs before republishing."
                }
            }
            finally { $prior.Dispose(); $next.Dispose() }
            Write-Output "Verified unchanged $target"
            return
        }
        [IO.File]::Move($temporary, $target)
        Write-Output "Built $target"
    }
    finally { if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) } }
}

Write-ToyboxDistribution 'Plugin'
if ($LoaderBase) { Write-ToyboxDistribution 'Win64' }
