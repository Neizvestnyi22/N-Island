# Собрать Assets\island.ico и docs\logo.png из картинок, которые нарисовал main.rs: pack.ps1 <папка с PNG> <корень проекта>
param([string]$from, [string]$root)
Add-Type -AssemblyName System.Drawing
function Get-Png($path) { $b = New-Object System.Drawing.Bitmap $path; $m = New-Object IO.MemoryStream; $b.Save($m, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $m.ToArray() }
function Get-Dib($path) {
    # маленькие размеры — обычным растром: его понимают все программы
    $b = New-Object System.Drawing.Bitmap $path; $n = $b.Width
    $m = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $m
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32); 1..6 | ForEach-Object { $w.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write($b.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([int]([math]::Ceiling($n / 32.0) * 4 * $n)))); $b.Dispose(); , $m.ToArray()
}
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$data = foreach ($n in $sizes) { if ($n -le 64) { if ($n -le 48) { , (Get-Dib "$from\icon-s-$n.png") } else { , (Get-Png "$from\icon-s-$n.png") } } else { , (Get-Png "$from\icon-$n.png") } }
$f = [IO.File]::Create("$root\Assets\island.ico"); $w = New-Object IO.BinaryWriter $f
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $n = $sizes[$i] % 256; $w.Write([byte]$n); $w.Write([byte]$n); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$data[$i].Length); $w.Write([int]$at); $at += $data[$i].Length }
foreach ($d in $data) { $w.Write([byte[]]$d) }
$w.Close()
[IO.File]::WriteAllBytes("$root\docs\logo.png", (Get-Png "$from\icon-1024.png"))
