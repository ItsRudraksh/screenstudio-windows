# Find MSBuild from the VS installation using vswhere
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"

if (-not (Test-Path $vswhere)) {
    Write-Error "vswhere.exe not found. Is Visual Studio installed?"
    exit 1
}

$msbuild = & $vswhere -latest `
    -requires Microsoft.Component.MSBuild `
    -find "MSBuild\**\Bin\MSBuild.exe" |
    Select-Object -First 1

if (-not $msbuild) {
    Write-Error "MSBuild.exe not found via vswhere."
    exit 1
}

Write-Host "Using MSBuild at: $msbuild"

& $msbuild src\ScreenStudio.App\ScreenStudio.App.csproj `
    /p:Configuration=Debug `
    /p:Platform=x64 `
    /nologo `
    /v:minimal

exit $LASTEXITCODE