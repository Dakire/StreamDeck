<#
.SYNOPSIS
    Remplit les manifestes winget de StreamDak depuis une release GitHub déjà publiée, puis les valide. N'envoie rien.

.DESCRIPTION
    Lit la release (version, date, adresse de l'installateur « self-contained »), prend la somme SHA-256 dans checksums.txt et la compare à celle que
    GitHub a calculée. Une pré-version, un brouillon ou une somme différente arrêtent le script.

    Résultat : <OutputDir>\manifests\d\Dakire\StreamDak\<version>\*.yaml, l'arborescence attendue par microsoft/winget-pkgs.
    L'envoi (demande de fusion) reste une étape manuelle : docs/RELEASING.md.

.PARAMETER Version
    Version publiée : 2.2.0 ou v2.2.0.

.PARAMETER OutputDir
    Dossier de sortie, artifacts/winget par défaut (ignoré par git).

.EXAMPLE
    ./installer/winget.ps1 -Version 2.2.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Version,
    [string]$OutputDir = (Join-Path (Split-Path $PSScriptRoot) 'artifacts\winget'),
    [string]$Repository = 'Dakire/StreamDeck'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version publiée attendue (2.2.0) : « $Version »" }

$headers = @{ 'User-Agent' = 'winget-manifest-script'; Accept = 'application/vnd.github+json' }
$release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases/tags/v$Version" -Headers $headers
if ($release.draft -or $release.prerelease) { throw "v$Version est un brouillon ou une pré-version : winget ne reçoit que les versions stables." }

$setupName = "StreamDak-$Version-self-contained-Setup.exe"
$setup = $release.assets | Where-Object name -EQ $setupName
$sums = $release.assets | Where-Object name -EQ 'checksums.txt'
if (-not $setup -or -not $sums) { throw "La release v$Version ne contient pas $setupName et checksums.txt." }

$sumsFile = New-TemporaryFile
try {
    Invoke-WebRequest -Uri $sums.browser_download_url -OutFile $sumsFile -Headers @{ 'User-Agent' = 'winget-manifest-script' } -UseBasicParsing
    $line = Get-Content $sumsFile | Where-Object { ($_ -split '\s+', 2)[1] -eq $setupName }
}
finally { Remove-Item $sumsFile -Force }
$hash = "$line".Split(' ')[0].ToUpperInvariant()
if ($hash -notmatch '^[0-9A-F]{64}$') { throw "Somme SHA-256 de $setupName introuvable dans checksums.txt." }
$digest = $setup.PSObject.Properties['digest']
if ($digest -and $digest.Value -and $digest.Value -ne "sha256:$($hash.ToLowerInvariant())") {
    throw "checksums.txt et GitHub ne donnent pas la même somme pour $setupName : manifestes non écrits."
}

$values = @{
    '@VERSION@' = $Version
    '@DATE@'    = ([datetime]$release.published_at).ToUniversalTime().ToString('yyyy-MM-dd')
    '@URL@'     = $setup.browser_download_url
    '@SHA256@'  = $hash
}
$target = Join-Path $OutputDir "manifests\d\Dakire\StreamDak\$Version"
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Force $target | Out-Null
foreach ($template in Get-ChildItem (Join-Path $PSScriptRoot 'winget') -Filter '*.yaml') {
    $text = [IO.File]::ReadAllText($template.FullName)
    foreach ($key in $values.Keys) { $text = $text.Replace($key, $values[$key]) }
    if ($text -match '@[A-Z0-9]+@') { throw "Valeur non remplie dans $($template.Name) : $($Matches[0])" }
    [IO.File]::WriteAllText((Join-Path $target $template.Name), $text, [Text.UTF8Encoding]::new($false))
}
Write-Host "Manifestes écrits : $target"

if (Get-Command winget -ErrorAction SilentlyContinue) {
    winget validate --manifest $target --disable-interactivity
    if ($LASTEXITCODE -ne 0) { throw "winget validate a échoué (code $LASTEXITCODE)" }
}
else { Write-Warning 'winget est absent de ce poste : manifestes non validés.' }
Write-Host 'Rien n''a été envoyé. Suite : docs/RELEASING.md, « winget ».'
