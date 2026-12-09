<#
.Synopsis
    Creates the example store's database when it is missing, then restores its objects and content from App_Data/CIRepository.
.Description
    With -LicenseFile, installs a new Xperience database named in appsettings.json through kentico-xperience-dbmanager,
    using the hash salt from appsettings.json so macro signatures in the repository stay valid. Then builds the project
    and runs Kentico's CI restore. The restore deletes objects that are not in the repository, so point the connection
    string at a database that holds only this example. Stop the running site first.
.Parameter LicenseFile
    Path to a text file with an Xperience license key. Give it to create the database; leave it out to restore into an existing one.
.Parameter AdminPassword
    Password for the administrator account of a new database. Required with -LicenseFile.
.Parameter SqlServer
    SQL Server instance for a new database.
#>
[CmdletBinding()]
param(
    [string]$LicenseFile,
    [string]$AdminPassword,
    [string]$SqlServer = 'localhost'
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if ($LicenseFile) {
        if (-not $AdminPassword) { throw 'Give -AdminPassword for the new database''s administrator account.' }
        $settings = Get-Content appsettings.json -Raw | ConvertFrom-Json
        $database = ([regex]'Initial Catalog=([^;]+)').Match($settings.ConnectionStrings.CMSConnectionString).Groups[1].Value

        dotnet tool restore
        dotnet kentico-xperience-dbmanager -- -s $SqlServer -d $database -a $AdminPassword --hash-string-salt $settings.CMSHashStringSalt --license-file $LicenseFile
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
