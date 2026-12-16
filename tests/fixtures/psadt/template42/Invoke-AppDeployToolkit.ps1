<#
Made-up template for the tests. It has the structure of a newer PSAppDeployToolkit 4 script, with none of its code.
#>

[CmdletBinding()]
param
(
    [System.String]$DeploymentType
)

## MARK: Variables
$adtSession = @{
    AppVendor = ''
    AppName = ''
    AppVersion = ''
    AppArch = ''
    AppLang = 'EN'
    AppRevision = '01'
    AppProcessesToClose = @()  # Example: @('excel')
    AppScriptVersion = '1.0.0'
    AppScriptDate = '2000-12-31'
    AppScriptAuthor = '<author name>'
}

## MARK: Pre-Install
New-Variable -Name Pre-Install -Force -Value {
    $saiwParams = @{
        AllowDefer = $true
        DeferTimes = 3
    }
    Show-ADTInstallationWelcome @saiwParams
    Show-ADTInstallationProgress
}

## MARK: Install
New-Variable -Name Install -Force -Value {
}

## MARK: Post-Install
New-Variable -Name Post-Install -Force -Value {
}

## MARK: Pre-Uninstall
New-Variable -Name Pre-Uninstall -Force -Value {
    Show-ADTInstallationProgress
}

## MARK: Uninstall
New-Variable -Name Uninstall -Force -Value {
}

## MARK: Pre-Repair
New-Variable -Name Pre-Repair -Force -Value {
}

## MARK: Repair
New-Variable -Name Repair -Force -Value {
}
