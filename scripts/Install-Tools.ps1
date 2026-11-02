# Restores the tools of the documentation pipeline from the tool manifest (.config/dotnet-tools.json):
# asma (assemblyanalyzer.tool), ks (bitwizards.knowledge.cli) and giki (giki.tool), and the Giki plugins.
# The tools are local to this repository, not global. Commands run as `dotnet tool run <tool>` or, in
# this repository, as `dotnet <tool>`; scripts here call them as `dotnet tool run`.
#
# The manifest names exact preview versions, because a manifest cannot float. While the tools are in
# preview, move them forward with scripts/Update-Tools.ps1.
$ErrorActionPreference = "Stop"
Push-Location "$PSScriptRoot/.."
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed" }

    foreach ($plugin in "Giki.Tables", "Giki.Rdf.Tool", "Giki.Diagrams.PlantUml", "Giki.PlantUml", "Giki.Mermaid") {
        dotnet tool run giki install --pkg $plugin
        if ($LASTEXITCODE -ne 0) { throw "giki install $plugin failed" }
    }
}
finally {
    Pop-Location
}
