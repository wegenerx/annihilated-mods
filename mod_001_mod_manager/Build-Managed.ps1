param(
    [Parameter(Mandatory)][string]$GameDirectory,
    [Parameter(Mandatory)][string]$Roslyn,
    [Parameter(Mandatory)][string]$Net6References,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$mods = Join-Path $Output 'modules'
New-Item -ItemType Directory -Force -Path $mods | Out-Null
$bep = Join-Path $GameDirectory 'BepInEx'
$refs = @(Get-ChildItem -LiteralPath $Net6References -Filter '*.dll' | ForEach-Object { '/r:' + $_.FullName })
$refs += @('BepInEx.Core', 'BepInEx.Unity.IL2CPP', '0Harmony', 'Il2CppInterop.Runtime') |
    ForEach-Object { "/r:$bep/core/$_.dll" }
$refs += @('Assembly-CSharp', 'Elringus.Naninovel.Runtime', 'Il2Cppmscorlib', 'UnityEngine.CoreModule',
    'UnityEngine.UIModule', 'UnityEngine.UI', 'UnityEngine.JSONSerializeModule', 'Unity.TextMeshPro') |
    ForEach-Object { "/r:$bep/interop/$_.dll" }
$ngSources = @(Get-ChildItem -Path "$PSScriptRoot/../mod_004_new_game_plus/*.cs" | ForEach-Object FullName)
$ngDll = Join-Path $mods 'Annihilated.NewGamePlus.dll'
& dotnet $Roslyn /nologo /nostdlib /t:library /deterministic "/out:$ngDll" @refs @ngSources
if ($LASTEXITCODE) { throw 'New Game Plus build failed.' }
$hash = (Get-FileHash -LiteralPath $ngDll).Hash
$qteDll = Join-Path $mods 'Annihilated.SkipCardQte.dll'
$qteSource = Join-Path $PSScriptRoot '../mod_006_skip_card_qte/SkipCardQte.cs'
& dotnet $Roslyn /nologo /nostdlib /t:library /deterministic /codepage:65001 "/out:$qteDll" @refs "/r:$bep/interop/UnityEngine.IMGUIModule.dll" $qteSource
if ($LASTEXITCODE) { throw 'Skip Card QTE build failed.' }
$qteHash = (Get-FileHash -LiteralPath $qteDll).Hash
$damageDir = Join-Path $PSScriptRoot '../mod_007_damage_9999'
$damageOptions = Join-Path $damageDir 'DamageOptions.cs'
$damageDll = Join-Path $mods 'Annihilated.Damage9999.dll'
& dotnet $Roslyn /nologo /nostdlib /t:library /deterministic "/out:$damageDll" @refs $damageOptions "$damageDir/Plugin.cs"
if ($LASTEXITCODE) { throw '9999 damage build failed.' }
$damageHash = (Get-FileHash -LiteralPath $damageDll).Hash
$fingerprints = Join-Path $Output 'ModuleFingerprints.cs'
Set-Content -LiteralPath $fingerprints -Encoding utf8 -Value @"
namespace AnnihilatedModManager
{
    internal static partial class ModuleCatalog
    {
        private const string NewGamePlusHash = "$hash";
        private const string SkipCardQteHash = "$qteHash";
        private const string Damage9999Hash = "$damageHash";
    }
}
"@
$catalog = Join-Path $PSScriptRoot "ModuleCatalog.cs"
$compatibility = "/resource:$PSScriptRoot/InstallerCompatibility.tsv,compatibility"
$managerDll = Join-Path $Output 'Annihilated.ModManager.dll'
& dotnet $Roslyn /nologo /nostdlib /t:library /deterministic "/out:$managerDll" @refs $compatibility $catalog $fingerprints $damageOptions "$PSScriptRoot/Plugin.cs" "$PSScriptRoot/ModSettings.cs"
if ($LASTEXITCODE) { throw 'Mod Manager build failed.' }

$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll `
    ("/out:" + [IO.Path]::GetFullPath((Join-Path $Output "ApplyModules.exe"))) $compatibility $catalog $fingerprints (Join-Path $PSScriptRoot "ApplyModules.cs")
if ($LASTEXITCODE) { throw 'Module helper build failed.' }
