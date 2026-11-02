# Moves the tools of the manifest (.config/dotnet-tools.json) to the newest preview.
# Commit the changed manifest: that is the version the pipeline of this repository uses.
$ErrorActionPreference = "Stop"
Push-Location "$PSScriptRoot/.."
try {
    foreach ($tool in "assemblyanalyzer.tool", "bitwizards.knowledge.cli", "giki.tool") {
        dotnet tool update $tool --prerelease
        if ($LASTEXITCODE -ne 0) { throw "dotnet tool update $tool failed" }
    }
}
finally {
    Pop-Location
}
