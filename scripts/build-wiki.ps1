# The documentation pipeline as plain commands, so that any CI tool can run the same steps:
#   dotnet build            the code
#   asma analyze            the code as triples      (wiki/.giki/code.ttl)
#   giki rdf-export         the wiki as triples      (wiki/.giki/wiki.ttl)
#   giki zip                the site, and the validations: wiki/.giki/validations/Export.ks is the export script
#                           of the wiki, which giki runs (a failed verify is exit code 3, the zip is written all the same)
# `ks` is in the tool manifest for the editor and for running single scripts (`dotnet tool run ks run ...`);
# `ks run` on the validation scripts alone is not a step: they need the `export` variable that only giki gives.
# Exit codes of the tools (decision 014): 0 ok, 1 the tool failed, 2 the command could not be carried out,
# 3 the content has errors. A step that does not end in 0 stops the script with that code.
# Run scripts/Install-Tools.ps1 once before.
param(
  [string]$Configuration = "Release",
  [string]$Output = "$PSScriptRoot/../site/wiki.zip"
)
$ErrorActionPreference = "Stop"

$root = Resolve-Path "$PSScriptRoot/.."
$wiki = Join-Path $root "wiki"
$giki = Join-Path $wiki ".giki"

function Step([string]$Name, [scriptblock]$Command) {
    Write-Host "== $Name"
    & $Command
    if ($LASTEXITCODE -ne 0) {
        $code = $LASTEXITCODE
        Write-Host "$Name failed (exit code $code)" -ForegroundColor Red
        exit $code
    }
}

Push-Location $root
try {
    Step "dotnet tool restore" { dotnet tool restore }
    Step "dotnet build" { dotnet build "src/web/FfAdmin.sln" -c $Configuration }
    Step "asma analyze" { dotnet tool run asma analyze "src/web/FfAdmin.sln" --configuration $Configuration > (Join-Path $giki "code.ttl") }
    Step "giki rdf-export" { dotnet tool run giki rdf-export -l -g $wiki -o (Join-Path $giki "wiki.ttl") }
    Step "giki zip" { New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null; dotnet tool run giki zip -l -g $wiki -o $Output }
}
finally {
    Pop-Location
}
