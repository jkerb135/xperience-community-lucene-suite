<#
.Synopsis
    Restores the example store's objects, content and search tuning from App_Data/CIRepository, creates its database first when
    asked, or seeds 60 days of demo search history.
.Description
    Without parameters, builds the project and runs Kentico's CI restore into the database named in appsettings.json. The restore
    deletes objects that are not in the repository, so point the connection string at a database that holds only this example.
    With -LicenseFile, first installs that database through kentico-xperience-dbmanager on the connection string's server, using the
    hash salt from appsettings.json so macro signatures in the repository stay valid.
    With -SeedHistory, only seeds search history; nothing is restored.
    Runs in Windows PowerShell 5.1 and PowerShell 7. Stop the running site first.
.Parameter LicenseFile
    Path to a text file with an Xperience license key. Give it to create the database; leave it out to restore into an existing one.
.Parameter AdminPassword
    Password for the administrator account of the new database. Required with -LicenseFile.
.Parameter SeedHistory
    Seeds demo search history for the Heartwood index. Needs the index and the Suite's tables, which the site creates when it first
    runs. Run it once per database: the seed runner only writes days before the earliest history it finds, so each run adds older days.
#>
[CmdletBinding(DefaultParameterSetName = 'Restore')]
param(
    [Parameter(ParameterSetName = 'Create', Mandatory)]
    [string]$LicenseFile,
    [Parameter(ParameterSetName = 'Create', Mandatory)]
    [string]$AdminPassword,
    [Parameter(ParameterSetName = 'Seed', Mandatory)]
    [switch]$SeedHistory
)

$ErrorActionPreference = 'Stop'

# Says how to get the index and the tables that seeding needs; both exist once the site has run.
$firstRunSteps = @"
Nothing was seeded. Do this first:
  1. Start the site: dotnet run --project "$PSScriptRoot"
  2. Wait until http://heartwood.localhost:41413/search?q=bowl lists products.
  3. Stop the site.
  4. Run restore.ps1 -SeedHistory again.
"@

# A relative path is relative to the caller's folder, not to this script's.
if ($LicenseFile) { $LicenseFile = (Resolve-Path -LiteralPath $LicenseFile).ProviderPath }

Push-Location $PSScriptRoot
try {
    # Windows PowerShell's ConvertFrom-Json refuses comments, so whole-line comments are dropped first.
    $settings = (Get-Content appsettings.json -Encoding UTF8) -notmatch '^\s*//' -join "`n" | ConvertFrom-Json
    $connectionString = $settings.ConnectionStrings.CMSConnectionString
    $target = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $connectionString
    $database = $target['Initial Catalog']

    if ($SeedHistory) {
        # Checked before the database is opened: without the index there are no Heartwood titles to seed from.
        $indexPath = Join-Path $PSScriptRoot 'App_Data/LuceneSearch/Heartwood'
        $index = Get-ChildItem (Join-Path $indexPath 'i-g*/segments*') -ErrorAction SilentlyContinue |
            Where-Object { $_.Directory.Name -notlike '*_taxonomy' }
        if (-not $index) { throw "The Heartwood index does not exist yet. $firstRunSteps" }

        $connection = New-Object System.Data.SqlClient.SqlConnection $connectionString
        try {
            $connection.Open()
            $command = $connection.CreateCommand()
            $command.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE name = 'LuceneSuite_SearchDaily'"
            if ([int]$command.ExecuteScalar() -eq 0) { throw "The Lucene Suite tables do not exist yet. $firstRunSteps" }
        }
        finally {
            $connection.Dispose()
        }

        # Passed in the process environment only, so the connection string is never on a command line or in the output.
        $names = 'LUCENESUITE_SEED_CONNECTIONSTRING', 'LUCENESUITE_SEED_CONFIRM', 'LUCENESUITE_SEED_INDEX', 'LUCENESUITE_SEED_INDEXPATH'
        $previous = @{}
        foreach ($name in $names) { $previous[$name] = [Environment]::GetEnvironmentVariable($name) }
        try {
            $env:LUCENESUITE_SEED_CONNECTIONSTRING = $connectionString
            $env:LUCENESUITE_SEED_CONFIRM = $database
            $env:LUCENESUITE_SEED_INDEX = 'Heartwood'
            $env:LUCENESUITE_SEED_INDEXPATH = $indexPath

            dotnet test (Join-Path $PSScriptRoot '../../tests/XperienceCommunity.Lucene.Suite.Tests') --filter SeedRunner --logger 'console;verbosity=detailed'
            if ($LASTEXITCODE -ne 0) { throw 'Seeding search history failed.' }
        }
        finally {
            foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
        }

        return
    }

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
