<#
.Synopsis
    Restores the example store's objects, content and search tuning from App_Data/CIRepository, and creates its database first when
    asked.
.Description
    Without parameters, builds the project and runs Kentico's CI restore into the database named in appsettings.json. The restore
    deletes objects that are not in the repository, so point the connection string at a database that holds only this example.
    With -LicenseFile, first installs that database through kentico-xperience-dbmanager on the connection string's server, using the
    hash salt from appsettings.json so macro signatures in the repository stay valid.
    Runs in Windows PowerShell 5.1 and PowerShell 7. Stop the running site first.
.Parameter LicenseFile
    Path to a text file with an Xperience license key. Give it to create the database; leave it out to restore into an existing one.
.Parameter AdminPassword
    Password for the administrator account of the new database. Required with -LicenseFile.
#>
[CmdletBinding(DefaultParameterSetName = 'Restore')]
param(
    [Parameter(ParameterSetName = 'Create', Mandatory)]
    [string]$LicenseFile,
    [Parameter(ParameterSetName = 'Create', Mandatory)]
    [string]$AdminPassword
)

$ErrorActionPreference = 'Stop'

# A relative path is relative to the caller's folder, not to this script's.
if ($LicenseFile) { $LicenseFile = (Resolve-Path -LiteralPath $LicenseFile).ProviderPath }

Push-Location $PSScriptRoot
try {
    # Windows PowerShell's ConvertFrom-Json refuses comments, so whole-line comments are dropped first.
    $settings = (Get-Content appsettings.json -Encoding UTF8) -notmatch '^\s*//' -join "`n" | ConvertFrom-Json
    $connectionString = $settings.ConnectionStrings.CMSConnectionString
    $target = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $connectionString
    $database = $target['Initial Catalog']

    if ($LicenseFile) {
        dotnet tool restore
        dotnet kentico-xperience-dbmanager -- -s $target['Data Source'] -d $database -a $AdminPassword --hash-string-salt $settings.CMSHashStringSalt --license-file $LicenseFile
        if ($LASTEXITCODE -ne 0) { throw 'Creating the database failed.' }
    }

    dotnet build --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

    dotnet run --no-build -- --kxp-ci-restore
    if ($LASTEXITCODE -ne 0) { throw 'The CI restore failed.' }
}
finally {
    Pop-Location
}
