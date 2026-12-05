#requires -Version 7.0
#requires -PSEdition Core

<#
.SYNOPSIS
    Copies the published Api win-x64 output into the UI win-x64 publish folder
    so WiX / portable zip / MSIX ship UI + Api together. Does not merge into
    linux-x64 (Flatpak stays client-only; Linux host package is separate).
#>

if (-not (Get-Command Import-PluginDependency -ErrorAction SilentlyContinue)) {
    $srcDir = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent
    $pluginSupportModulePath = Join-Path $srcDir "modules/Engine/PluginSupport.psm1"
    if (Test-Path $pluginSupportModulePath -PathType Leaf) {
        Import-Module $pluginSupportModulePath -Force -Global -ErrorAction Stop
    }
}

function Invoke-Plugin {
    param(
        [Parameter(Mandatory = $true)]
        $Settings
    )

    Import-PluginDependency -ModuleName "Logging" -RequiredCommand "Write-Log"
    Import-PluginDependency -ModuleName "EngineContext" -RequiredCommand "Set-EngineFact"
    Import-PluginDependency -ModuleName "DesktopPackSupport" -RequiredCommand "Get-PluginPropertyValue"

    $pluginSettings = $Settings
    $sharedSettings = $Settings.context
    $artifactsDirectory = $sharedSettings.artifactsDirectory
    if ([string]::IsNullOrWhiteSpace([string]$artifactsDirectory)) {
        throw "MergeApiPublish requires artifactsDirectory on the shared context."
    }

    $uiProject = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'uiProjectName' -Default 'MaksIT.PostClient.UI')
    $apiProject = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'apiProjectName' -Default 'MaksIT.PostClient')
    $runtimeIdentifier = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'runtimeIdentifier' -Default 'win-x64')
    $requiredApiFile = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'requiredApiFile' -Default 'MaksIT.PostClient.exe')

    $uiDir = Join-Path (Join-Path $artifactsDirectory $uiProject) $runtimeIdentifier
    $apiDir = Join-Path (Join-Path $artifactsDirectory $apiProject) $runtimeIdentifier

    if (-not (Test-Path -LiteralPath $uiDir -PathType Container)) {
        throw "MergeApiPublish UI publish folder not found: $uiDir"
    }

    if (-not (Test-Path -LiteralPath $apiDir -PathType Container)) {
        throw "MergeApiPublish Api publish folder not found: $apiDir"
    }

    $apiExe = Join-Path $apiDir $requiredApiFile
    if (-not (Test-Path -LiteralPath $apiExe -PathType Leaf)) {
        throw "MergeApiPublish required Api binary missing: $apiExe"
    }

    Write-Log -Level "STEP" -Message "Merging Api publish into UI folder ($runtimeIdentifier)..."
    Copy-Item -Path (Join-Path $apiDir '*') -Destination $uiDir -Recurse -Force
    $merged = Join-Path $uiDir $requiredApiFile
    if (-not (Test-Path -LiteralPath $merged -PathType Leaf)) {
        throw "MergeApiPublish failed to place $requiredApiFile under $uiDir"
    }

    Write-Log -Level "OK" -Message "  Api merged into: $uiDir"

    $publishOutputs = @(Get-EngineFact -Context $sharedSettings -Namespace 'dotnet' -Name 'publishOutputs' -Default @())
    $filtered = @(
        $publishOutputs |
            Where-Object {
                -not (
                    [string]$_.projectName -eq $apiProject `
                    -and [string]$_.runtimeIdentifier -eq $runtimeIdentifier
                )
            }
    )
    Set-EngineFact -Context $sharedSettings -Namespace 'dotnet' -Name 'publishOutputs' -Value $filtered -Overwrite Replace
}

Export-ModuleMember -Function Invoke-Plugin
