# Сборка релизов N-Island в папку dist\
#   .\build.ps1            — все варианты
#   .\build.ps1 -Only x64  — только полная версия x64
#
# NIsland-<версия>-win-x64.zip       — всё внутри, ничего ставить не нужно (рекомендуется)
# NIsland-<версия>-win-x86.zip       — для старых 32-битных Windows 10
# NIsland-<версия>-win-x64-lite-net10.exe — маленький файл, нужен .NET 10 Desktop Runtime. Номер .NET в имени обязателен:
#   по нему обновление проверяет, есть ли такая среда на ПК. Имя «…-lite.exe» больше не использовать — версии до 2.9
#   поставили бы такой файл без проверки и перестали бы запускаться у тех, у кого только .NET 8.
#
# Полные версии не сжимаются внутри exe: так Windows подгружает код прямо из файла и памяти уходит меньше,
# а размер скачивания уменьшает zip. SHA256SUMS.txt нужен встроенному обновлению — оно сверяет файл перед установкой.

param([string]$Only = "")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
# номер .NET — из TargetFramework; «dotnet» из PATH бывает без нужного SDK — тогда берём SDK из профиля пользователя
$net = [regex]::Match((Get-Content NIsland.csproj -Raw), '<TargetFramework>net(\d+)\.').Groups[1].Value
$dotnet = "dotnet"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (& dotnet --list-sdks 2>$null | Where-Object { [int]($_ -split '\.')[0] -ge $net })) { $dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe" }

# Полные версии несут .NET в себе: в них должен попасть последний выпуск с исправлениями безопасности.
$bundled = (& $dotnet msbuild NIsland.csproj -getProperty:BundledNETCoreAppPackageVersion | Out-String).Trim()
try { $latest = (Invoke-RestMethod "https://builds.dotnet.microsoft.com/dotnet/release-metadata/$net.0/releases.json" -UseBasicParsing)."latest-runtime" }
catch { $latest = $null; Write-Warning "Не удалось узнать последнюю версию .NET: $($_.Exception.Message)" }
if ($latest -and $Only -ne "lite" -and [version]$bundled -lt [version]$latest) { throw "В SDK лежит .NET $bundled, а последний — $latest. Обнови SDK: https://dotnet.microsoft.com/download/dotnet/$net.0" }
"Встраиваем .NET $bundled (последний: $latest)"
$version = ([xml](Get-Content NIsland.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
New-Item -ItemType Directory -Force dist | Out-Null

# Встроенный эквалайзер: официальный установщик Equalizer APO вшивается в exe (кнопка «Установить» работает без интернета).
# Берём с SourceForge и сверяем SHA-256, опубликованный проектом; не совпал — сборка останавливается.
$eqFile = "obj\eqapo\EqualizerAPO-x64-1.4.2.exe"
$eqSha = "7403BE7427BBE1936A40DDED082829B6E217FC4F5990FEE5CBA501F0AE055AFA"
if (-not (Test-Path $eqFile) -or (Get-FileHash $eqFile -Algorithm SHA256).Hash -ne $eqSha) {
    New-Item -ItemType Directory -Force (Split-Path $eqFile) | Out-Null
    Invoke-WebRequest "https://sourceforge.net/projects/equalizerapo/files/1.4.2/EqualizerAPO-x64-1.4.2.exe/download" -OutFile $eqFile -UserAgent "Wget/1.21" -UseBasicParsing
    if ((Get-FileHash $eqFile -Algorithm SHA256).Hash -ne $eqSha) { Remove-Item $eqFile -Force; throw "Equalizer APO: SHA-256 не совпал — файл не тот" }
}

# Ядро на Rust собирает сам проект; в релизной сборке оно обязано быть, иначе пользователи молча получат медленный вариант.
if (-not (Test-Path "$env:USERPROFILE\.cargo\bin\cargo.exe")) { throw "Нужен Rust: https://rustup.rs (ставится в папку пользователя)" }
# 32-битное ядро собирает отдельный набор Rust (имя — в NIsland.csproj, Rust32)
$rust32 = ([xml](Get-Content "$PSScriptRoot\NIsland.csproj" -Raw)).SelectSingleNode("//Rust32").InnerText
if ((!$Only -or $Only -eq "x86") -and -not (Test-Path "$env:USERPROFILE\.rustup\toolchains\$rust32")) { throw "Для 32-битной сборки: rustup toolchain install $rust32 --profile minimal --force-non-host" }

function Build($rid, $self, $suffix) {
    $out = "obj\dist-$rid$suffix"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $dotnet publish NIsland.csproj -c Release -r $rid --self-contained $self -p:PublishSingleFile=true -p:DebugType=none `
        -p:IncludeNativeLibrariesForSelfExtract=true -o $out -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "сборка $rid$suffix не удалась" }
    $name = "NIsland-$version-$rid$suffix"
    if ($self) {
        Copy-Item README.txt "$out\README.txt" -Force
        Copy-Item THIRD-PARTY-NOTICES.txt "$out\THIRD-PARTY-NOTICES.txt" -Force
        Compress-Archive -Path "$out\NIsland.exe", "$out\README.txt", "$out\THIRD-PARTY-NOTICES.txt" -DestinationPath "dist\$name.zip" -Force -CompressionLevel Optimal
        "{0,-40} {1,8:N1} МБ" -f "$name.zip", ((Get-Item "dist\$name.zip").Length / 1MB)
    } else {
        Copy-Item "$out\NIsland.exe" "dist\$name.exe" -Force
        "{0,-40} {1,8:N1} МБ" -f "$name.exe", ((Get-Item "dist\$name.exe").Length / 1MB)
    }
}

if (!$Only -or $Only -eq "x64")  { Build "win-x64" $true "" }
if (!$Only -or $Only -eq "x86")  { Build "win-x86" $true "" }
if (!$Only -or $Only -eq "lite") { Build "win-x64" $false "-lite-net$net" }

# только файлы этой версии: в dist могут лежать сборки прошлых
Get-ChildItem "dist\NIsland-$version-*" | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_ -Algorithm SHA256).Hash, $_.Name } | Set-Content dist\SHA256SUMS.txt -Encoding ascii
"Готово: dist\"
