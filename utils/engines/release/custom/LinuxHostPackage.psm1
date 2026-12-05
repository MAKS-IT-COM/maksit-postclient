#requires -Version 7.0
#requires -PSEdition Core

<#
.SYNOPSIS
    Builds a linux-x64 host tarball with Api binaries + install/upgrade/uninstall
    scripts (systemd). Flatpak remains a separate client-only artifact.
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
    Import-PluginDependency -ModuleName "EngineContext" -RequiredCommand "Add-ReleaseAssetPaths"
    Import-PluginDependency -ModuleName "DesktopPackSupport" -RequiredCommand "Get-PluginPropertyValue"

    $pluginSettings = $Settings
    $sharedSettings = $Settings.context
    $scriptDir = $sharedSettings.scriptDir
    $artifactsDirectory = $sharedSettings.artifactsDirectory
    $version = [string]$sharedSettings.version
    if ([string]::IsNullOrWhiteSpace([string]$artifactsDirectory)) {
        throw "LinuxHostPackage requires artifactsDirectory on the shared context."
    }

    if ([string]::IsNullOrWhiteSpace($version)) {
        throw "LinuxHostPackage requires version on the shared context."
    }

    $apiProject = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'apiProjectName' -Default 'MaksIT.PostClient')
    $runtimeIdentifier = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'runtimeIdentifier' -Default 'linux-x64')
    $requiredApiFile = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'requiredApiFile' -Default 'MaksIT.PostClient')
    $scriptsDirSetting = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'scriptsDir' -Default '..\..\..\packaging\linux')
    $tarballPattern = [string](Get-PluginPropertyValue -PluginSettings $pluginSettings -Name 'tarballNamePattern' -Default 'postclient-api-{version}-linux-x64.tar.gz')

    $apiDir = Join-Path (Join-Path $artifactsDirectory $apiProject) $runtimeIdentifier
    if (-not (Test-Path -LiteralPath $apiDir -PathType Container)) {
        Write-Log -Level "WARN" -Message "LinuxHostPackage skipped: Api publish folder missing ($apiDir)."
        return
    }

    $apiBinary = Join-Path $apiDir $requiredApiFile
    if (-not (Test-Path -LiteralPath $apiBinary -PathType Leaf)) {
        throw "LinuxHostPackage required Api binary missing: $apiBinary"
    }

    $scriptsDir = if ([System.IO.Path]::IsPathRooted($scriptsDirSetting)) {
        $scriptsDirSetting
    }
    else {
        [System.IO.Path]::GetFullPath((Join-Path $scriptDir $scriptsDirSetting))
    }

    foreach ($name in @('install.sh', 'upgrade.sh', 'uninstall.sh')) {
        $path = Join-Path $scriptsDir $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "LinuxHostPackage missing script: $path"
        }
    }

    $stageRoot = Join-Path $artifactsDirectory ('.linux-host-' + [guid]::NewGuid().ToString('N'))
    $payloadRoot = Join-Path $stageRoot 'postclient-api'
    New-Item -ItemType Directory -Path $payloadRoot | Out-Null
    try {
        Write-Log -Level "STEP" -Message "Staging Linux host Api package..."
        Copy-Item -Path (Join-Path $apiDir '*') -Destination $payloadRoot -Recurse -Force
        foreach ($name in @('install.sh', 'upgrade.sh', 'uninstall.sh', 'maksit-postclient-sync.service')) {
            $source = Join-Path $scriptsDir $name
            if (Test-Path -LiteralPath $source -PathType Leaf) {
                Copy-Item -LiteralPath $source -Destination (Join-Path $payloadRoot $name) -Force
            }
        }

        $tarballName = $tarballPattern.Replace('{version}', $version)
        $tarballPath = Join-Path $artifactsDirectory $tarballName
        if (Test-Path -LiteralPath $tarballPath) {
            Remove-Item -LiteralPath $tarballPath -Force
        }

        $tarExe = Get-Command tar -ErrorAction SilentlyContinue
        if ($null -eq $tarExe) {
            throw "LinuxHostPackage requires tar on PATH to create $tarballName"
        }

        Push-Location $stageRoot
        try {
            & tar -czf $tarballPath 'postclient-api'
            if ($LASTEXITCODE -ne 0) {
                throw "tar failed creating $tarballPath (exit $LASTEXITCODE)"
            }
        }
        finally {
            Pop-Location
        }

        Write-Log -Level "OK" -Message "  Linux host package: $tarballPath"
        Add-ReleaseAssetPaths -Context $sharedSettings -Path @($tarballPath)
    }
    finally {
        if (Test-Path -LiteralPath $stageRoot) {
            Remove-Item -LiteralPath $stageRoot -Recurse -Force
        }
    }
}

Export-ModuleMember -Function Invoke-Plugin
