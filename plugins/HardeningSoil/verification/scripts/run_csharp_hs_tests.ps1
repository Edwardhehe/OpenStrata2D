# Optional: run focused HardeningSoil C# unit tests (no commit)
$ErrorActionPreference = "Continue"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path
$Ver = Resolve-Path (Join-Path $PSScriptRoot "..")
$log = Join-Path $Ver "logs\csharp_hs_tests.log"
$dst = Join-Path $Ver "results\csharp_tests"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
$proj = Join-Path $Root "src\Geo2D.Tests\Geo2D.Tests.csproj"
# Focused: material props / small-strain / HS Tcl emit (avoid long FE solves if filter misses)
$filter = "FullyQualifiedName~HardeningSoilMaterialTests"
Push-Location $Root
try {
  $out = & dotnet test $proj --filter $filter --nologo -v q 2>&1
  $out | Tee-Object -FilePath $log
  $code = $LASTEXITCODE
} finally { Pop-Location }
Copy-Item -Force $log (Join-Path $dst "dotnet_test_HardeningSoilMaterialTests.log") -ErrorAction SilentlyContinue
# Also HsOpensees props emit tests (may include slower)
$log2 = Join-Path $Ver "logs\csharp_hs_opensees.log"
$filter2 = "FullyQualifiedName~HsOpenseesCsharpSolveTests.WriteTcl_Emits|FullyQualifiedName~HsOpenseesCsharpSolveTests.Props16|FullyQualifiedName~DbToTclRoundTripTests"
Push-Location $Root
try {
  $out2 = & dotnet test $proj --filter $filter2 --nologo -v q 2>&1
  $out2 | Tee-Object -FilePath $log2
  $code2 = $LASTEXITCODE
} finally { Pop-Location }
Copy-Item -Force $log2 (Join-Path $dst "dotnet_test_HsOpensees_emit.log") -ErrorAction SilentlyContinue
Write-Host "HardeningSoilMaterialTests exit=$code ; emit/filter exit=$code2"
if ($code -ne 0) { exit $code }
