# このフォルダにあるMOD(Sts2CoachReview。オールインワン版は SpireReplay も)を、ゲームの mods フォルダに入れる。
# AI本体(AI Coach、jkomiyama さん作、MIT)がまだ無ければ、同梱の公式の物をゲームのフォルダの Sts2Coach_AI に置いて、その公式のインストーラーを動かす。
# -Uninstall で外す。-NoAI でAI本体には触らない。-Cpu でGPUを使わない
param([string]$Game = '', [switch]$Uninstall, [switch]$NoAI, [switch]$Cpu)
$ErrorActionPreference = 'Stop'
# 日本語の Windows なら日本語、ほかは英語で出す
$ja = (Get-UICulture).TwoLetterISOLanguageName -eq 'ja'
function T([string]$j, [string]$e) { if ($ja) { $j } else { $e } }
function Find-Game {
    $roots = @()
    try { $roots += (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath } catch {}
    $roots += 'C:\Program Files (x86)\Steam'
    foreach ($r in @($roots)) {
        $v = Join-Path $r 'steamapps\libraryfolders.vdf'
        if (Test-Path $v) { Select-String -Path $v -Pattern '"path"\s+"([^"]+)"' | ForEach-Object { $roots += $_.Matches[0].Groups[1].Value -replace '\\\\', '\' } }
    }
    foreach ($r in $roots) { $g = Join-Path $r 'steamapps\common\Slay the Spire 2'; if (Test-Path (Join-Path $g 'SlayTheSpire2.exe')) { return $g } }
    return ''
}
if (-not $Game) { $Game = Find-Game }
if (-not $Game -or -not (Test-Path (Join-Path $Game 'SlayTheSpire2.exe'))) { Write-Host (T 'ゲームのフォルダが見つかりません。install.bat -Game "ゲームのフォルダ" で指定してください。' 'Could not find the game folder. Run: install.bat -Game "path of the game folder"'); exit 1 }
if (Get-Process SlayTheSpire2 -ErrorAction SilentlyContinue) { Write-Host (T 'ゲームを閉じてから、もう一度実行してください。' 'Close the game, then run this again.'); exit 1 }
$modsDir = Join-Path $Game 'mods'; $aiDir = Join-Path $Game 'Sts2Coach_AI'; $aiMod = Join-Path $modsDir 'Sts2Coach'
$mods = Get-ChildItem $PSScriptRoot -Directory | Where-Object { Test-Path (Join-Path $_.FullName ($_.Name + '.json')) }
if (-not $mods) { Write-Host (T 'MODのフォルダが見つかりません。zip を全部展開してから、もう一度実行してください。' 'Could not find the mod folder. Extract the whole zip first, then run this again.'); exit 1 }
if ($Uninstall) {
    foreach ($m in $mods) {
        $to = Join-Path (Join-Path $Game 'mods') $m.Name
        if (Test-Path $to) { Remove-Item $to -Recurse -Force; Write-Host "$(T '外しました' 'Removed'): $($m.Name)" } else { Write-Host "$(T '入っていません' 'Not installed'): $($m.Name)" }
    }
    if (Test-Path $aiDir) {                                                 # このインストーラーで入れたAI本体
        $a = Read-Host (T 'AI本体(AI Coach、約5GB)も消しますか? 消すなら y、残すなら Enter' 'Remove the AI (AI Coach, about 5 GB) too? Type y to remove it, or press Enter to keep it')
        if ($a -eq 'y') { foreach ($d in $aiMod, $aiDir) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }; Write-Host (T 'AI本体も消しました。' 'The AI was removed too.') } else { Write-Host (T 'AI本体は残しました。' 'The AI was kept.') }
    }
    Write-Host (T '遊んだ記録は残っています(%LOCALAPPDATA%\Sts2CoachReview)。' 'Your run records are still there (%LOCALAPPDATA%\Sts2CoachReview).')
    exit 0
}
New-Item -ItemType Directory -Force $modsDir | Out-Null

# ---- AI本体 ----
function Test-AI {                                                          # 入っていて、AIの場所に Python とモデルがあるか
    $f = Join-Path $aiMod 'server_dir.txt'
    if (-not (Test-Path (Join-Path $aiMod 'Sts2Coach.dll')) -or -not (Test-Path $f)) { return $false }
    $d = (Get-Content $f -Raw -Encoding UTF8).Trim()
    return ($d -and (Test-Path (Join-Path $d '.venv/Scripts/python.exe')) -and (Test-Path (Join-Path $d 'models/coach-latest-ema.pt')))
}
$ai = Join-Path $PSScriptRoot 'AI_Coach'
if ($NoAI) { }
elseif (Test-AI) { Write-Host (T 'AI本体(AI Coach)は、もう入っています。そのまま使います。' 'AI Coach is already installed. Using it as it is.') }
elseif (Test-Path $ai) {
    try { $free = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($Game)).AvailableFreeSpace / 1GB } catch { $free = 99 }
    if ($free -lt 7 -and -not (Test-Path (Join-Path $aiDir '.venv'))) { Write-Host ((T 'ゲームのあるドライブの空きが足りません(今 {0:N1}GB、7GB以上必要です)。空けてから、もう一度実行してください。' 'Not enough free space on the drive of the game (now {0:N1} GB, 7 GB or more is needed). Free some space, then run this again.') -f $free); exit 1 }
    Write-Host ''
    Write-Host (T 'AI本体(AI Coach、jkomiyama さん作)を入れます。' 'Installing the AI (AI Coach by jkomiyama).')
    Write-Host (T "約5GBをダウンロードします。回線によって数分〜数十分かかります。置き場所: $aiDir" "This downloads about 5 GB and can take from a few minutes to tens of minutes. Folder: $aiDir")
    Write-Host (T '途中で止まっても、もう一度 install.bat を押せば、終わった所は飛ばして続けます。' 'If it stops halfway, run install.bat again: it skips what is already done.')
    Write-Host ''
    New-Item -ItemType Directory -Force $aiDir | Out-Null
    Copy-Item (Join-Path $ai '*') $aiDir -Recurse -Force
    try { Get-ChildItem $aiDir -Recurse -File -Include *.ps1, *.dll, *.bat | Unblock-File } catch {}
    $o = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $aiDir 'scripts/install_release.ps1'), '-Game', $Game)      # -Language は付けない(公式の配布版だと、言語の一覧のフォルダが無くて止まる)。言語はゲームの表示に合わせて決まる
    if ($Cpu) { $o += '-Cpu' }
    $shell = if (Get-Command powershell -ErrorAction SilentlyContinue) { 'powershell' } else { 'pwsh' }
    & $shell @o
    if ($LASTEXITCODE -ne 0 -or -not (Test-AI)) {
        Write-Host ''
        Write-Host (T 'AI本体を入れられませんでした。上に出た英語の文が理由です。' 'Could not install the AI. The reason is in the messages above.')
        Write-Host (T 'もう一度 install.bat を押してみてください(終わった所は飛ばします)。それでもだめなら、この画面の写真を付けて知らせてください。' 'Try install.bat once more (it skips what is already done). If it still fails, please open an issue with a screenshot of this window.')
        Write-Host 'https://github.com/kagekage4113-lab/ReviewSpire/issues'
        exit 1
    }
    Write-Host ''
}
foreach ($m in $mods) {
    $to = Join-Path (Join-Path $Game 'mods') $m.Name
    if (Test-Path $to) { Remove-Item $to -Recurse -Force }
    Copy-Item $m.FullName $to -Recurse
    try { Get-ChildItem $to -Recurse -File | Unblock-File } catch {}
    Write-Host "$(T '入れました' 'Installed'): $to"
}
if (-not (Test-Path (Join-Path $aiMod 'Sts2Coach.dll'))) {
    Write-Host ''
    Write-Host (T 'AI本体(AI Coach)がまだ入っていません。' 'AI Coach is not installed yet. ') 'https://github.com/jkomiyama/sts2_coaching/releases'
} else {
    Write-Host ''
    Write-Host (T '終わりました。Steam からふつうにゲームを起動して遊ぶだけです。' 'Done. Just start the game from Steam as usual and play.')
    Write-Host (T 'MODを読み込むか聞かれたら、許可してください。終わったランは、最初の画面の右上のボタンから見られます。' 'If the game asks whether to load mods, allow it. After a run, use the button at the top right of the main menu.')
}
