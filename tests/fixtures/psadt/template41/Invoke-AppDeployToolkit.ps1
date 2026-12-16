<#
Made-up template for the tests. It has the structure of a PSAppDeployToolkit 4.1 script, with none of its code.
#>

[CmdletBinding()]
param
(
    [ValidateSet('Install', 'Uninstall', 'Repair')]
    [System.String]$DeploymentType,
    [ValidateSet('Auto', 'Interactive', 'NonInteractive', 'Silent')]
    [System.String]$DeployMode
)

## MARK: Variables
$adtSession = @{
    # App variables.
    AppVendor = ''
    AppName = ''
    AppVersion = ''
    AppArch = ''
    AppLang = 'EN'
    AppRevision = '01'
    AppSuccessExitCodes = @(0)
    AppRebootExitCodes = @(1641, 3010)
    AppProcessesToClose = @()  # Example: @('excel', @{ Name = 'winword'; Description = 'Microsoft Word' })
    AppScriptVersion = '1.0.0'
    AppScriptDate = '2000-12-31'
    AppScriptAuthor = '<author name>'
    RequireAdmin = $true
}

function Install-ADTDeployment
{
    ## MARK: Pre-Install
    $saiwParams = @{
        AllowDefer = $true
        DeferTimes = 3
        CheckDiskSpace = $true
        PersistPrompt = $true
    }
    Show-ADTInstallationWelcome @saiwParams
    Show-ADTInstallationProgress

    ## <Perform Pre-Installation tasks here>


    ## MARK: Install
    if ($adtSession.UseDefaultMsi)
    {
        Start-ADTMsiProcess -Action $adtSession.DeploymentType -FilePath $adtSession.DefaultMsiFile
    }

    ## <Perform Installation tasks here>


    ## MARK: Post-Install
    ## <Perform Post-Installation tasks here>
}

function Uninstall-ADTDeployment
{
    ## MARK: Pre-Uninstall
    Show-ADTInstallationProgress

    ## <Perform Pre-Uninstallation tasks here>


    ## MARK: Uninstall
    ## <Perform Uninstallation tasks here>


    ## MARK: Post-Uninstallation
    ## <Perform Post-Uninstallation tasks here>
}

function Repair-ADTDeployment
{
    ## MARK: Pre-Repair
    ## <Perform Pre-Repair tasks here>


    ## MARK: Repair
    ## <Perform Repair tasks here>


    ## MARK: Post-Repair
    ## <Perform Post-Repair tasks here>
}

## MARK: Initialization
Import-Module -FullyQualifiedName @{ ModuleName = "$PSScriptRoot\PSAppDeployToolkit\PSAppDeployToolkit.psd1"; Guid = '8c3c366b-8606-4576-9f2d-4051144f7ca2'; ModuleVersion = '4.1.8' } -Force

## MARK: Invocation
& "$($adtSession.DeploymentType)-ADTDeployment"
