[CmdletBinding()]
param([string]$FFmpegPath)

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

$project = Join-Path $PSScriptRoot 'src\ScreenStudio.App\ScreenStudio.App.csproj'
$bundledFFmpeg = Join-Path (Split-Path -Parent $project) 'Assets\ffmpeg\ffmpeg.exe'
$buildArguments = @($project, '/restore', '/p:Configuration=Debug', '/p:Platform=x64', '/nologo', '/v:minimal')

if (-not $FFmpegPath -and -not (Test-Path -LiteralPath $bundledFFmpeg -PathType Leaf)) {
    $FFmpegPath = (Get-Command ffmpeg.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (-not $FFmpegPath) {
        Write-Error 'FFmpeg is required for encoding and export. Add ffmpeg.exe to PATH or specify -FFmpegPath.'
        exit 1
    }
}

if ($FFmpegPath) {
    if (-not (Test-Path -LiteralPath $FFmpegPath -PathType Leaf)) {
        Write-Error "FFmpeg executable not found at: $FFmpegPath"
        exit 1
    }
    $buildArguments += "/p:FFmpegPath=$((Resolve-Path -LiteralPath $FFmpegPath).Path)"
}

& $msbuild @buildArguments

exit $LASTEXITCODE
