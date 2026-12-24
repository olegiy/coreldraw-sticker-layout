param(
    [string]$CorelInterop,
    [string]$Python = 'python',
    [switch]$Test
)
$ErrorActionPreference='Stop'

if(!$CorelInterop){
    $installed=Get-ItemProperty 'HKLM:\SOFTWARE\Corel\CorelDRAW\27.0' -ErrorAction SilentlyContinue
    if(!$installed.ProgramsDir){throw 'Для сборки требуется CorelDRAW 2026 x64 или параметр -CorelInterop.'}
    $CorelInterop=Join-Path $installed.ProgramsDir 'Assemblies\Corel.Interop.VGCore.dll'
}
$interop=(Resolve-Path -LiteralPath $CorelInterop).Path
$exe=(& $Python -c "import sys; assert sys.version_info[:2]==(3,12); print(sys.executable)")
if($LASTEXITCODE -ne 0){throw 'Python 3.12 required / Требуется Python 3.12'}
Push-Location (Join-Path $PSScriptRoot 'sticker-layout-button')
try {
    dotnet publish StickerLayout.csproj -c Release -r win-x64 --self-contained true "-p:CorelInterop=$interop" -o bin/portable
    if($LASTEXITCODE){throw 'Build failed / Ошибка сборки'}
    [IO.File]::WriteAllText((Join-Path (Get-Location) 'bin\portable\python-path.txt'),$exe)
    if($Test){
        dotnet run --project checks/CheckRolls.csproj -c Release "-p:CorelInterop=$interop" -- bin/portable
        if($LASTEXITCODE){throw 'Tests failed / Ошибка проверки'}
    }
} finally { Pop-Location }

