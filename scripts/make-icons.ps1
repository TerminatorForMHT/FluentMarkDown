#requires -Version 5.1
<#
.SYNOPSIS
    生成 Fluent Markdown 的应用图标（AppIcon.png 与多尺寸 AppIcon.ico）。

.DESCRIPTION
    依据 Microsoft Learn 的 Windows 应用图标官方指南绘制：
      · Design guidelines for Windows app icons
        https://learn.microsoft.com/windows/apps/design/iconography/app-icon-design
      · Construct your Windows App's Icon
        https://learn.microsoft.com/windows/apps/design/iconography/app-icon-construction

    设计要点：
      · 隐喻：一叠文稿（浅色正文页 + 蓝色后页 + 翻折的折角）与一支正在书写的钢笔，
        不超过两个隐喻、无字母或文字；
      · 轮廓：透明背景上的自由剪影（不使用圆角矩形底板），对齐 48×48 网格，
        外曲线圆角 2 px、内曲线（折角）1 px；
      · 颜色：同一蓝色系调色板（浅 / 中 / 深三档），柔和渐变沿 120°（光来自左上）；
      · 层次：平面层叠；投影（前页投向后页、折角与钢笔投向前页）只裁剪在下层图形内部，
        不溢出到透明背景；
      · 尺寸：16 / 20 / 24 / 30 / 32 / 36 / 40 / 48 / 60 / 64 / 72 / 80 / 96 / 128 / 256，
        小尺寸按官方"缩放时简化细节"原则减少正文行、隐藏笔夹并加粗笔画。

.PARAMETER ResourcesDirectory
    输出目录，默认为 src/FluentMarkdown.App/Resources。

.PARAMETER PreviewPath
    可选；指定后额外输出一张多尺寸 / 明暗背景对照预览图（不受版本控制，例如 .screenshots/icon-preview.png）。

.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\make-icons.ps1

.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\make-icons.ps1 -PreviewPath .screenshots\icon-preview.png
#>
[CmdletBinding()]
param(
    [string]$ResourcesDirectory = '',
    [string]$PreviewPath = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ResourcesDirectory)) {
    $ResourcesDirectory = Join-Path $PSScriptRoot '..\src\FluentMarkdown.App\Resources'
}
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

$script:Cw = [System.Windows.Media.SweepDirection]::Clockwise
$script:RoundCap = [System.Windows.Media.PenLineCap]::Round
$script:RoundJoin = [System.Windows.Media.PenLineJoin]::Round
$script:Dir120X = 0.8660254
$script:Dir120Y = 0.5

# ---------------------------------------------------------------------------
# 几何构造（全部在 48×48 网格内设计）
# ---------------------------------------------------------------------------

function New-Pt([double]$x, [double]$y) { return New-Object System.Windows.Point($x, $y) }
function New-Sz([double]$w, [double]$h) { return New-Object System.Windows.Size($w, $h) }

# 文稿页：左上 / 左下 / 右下为外圆角，右上角为折角切边。
function New-PageGeometry {
    param([double]$X0, [double]$Y0, [double]$X1, [double]$Y1, [double]$Fold, [double]$Radius)
    $g = New-Object System.Windows.Media.StreamGeometry
    $ctx = $g.Open()
    $ctx.BeginFigure((New-Pt ($X0 + $Radius) $Y0), $true, $true)
    $ctx.LineTo((New-Pt ($X1 - $Fold) $Y0), $true, $false)
    $ctx.LineTo((New-Pt $X1 ($Y0 + $Fold)), $true, $false)
    $ctx.LineTo((New-Pt $X1 ($Y1 - $Radius)), $true, $false)
    $ctx.ArcTo((New-Pt ($X1 - $Radius) $Y1), (New-Sz $Radius $Radius), 0, $false, $script:Cw, $true, $false)
    $ctx.LineTo((New-Pt ($X0 + $Radius) $Y1), $true, $false)
    $ctx.ArcTo((New-Pt $X0 ($Y1 - $Radius)), (New-Sz $Radius $Radius), 0, $false, $script:Cw, $true, $false)
    $ctx.LineTo((New-Pt $X0 ($Y0 + $Radius)), $true, $false)
    $ctx.ArcTo((New-Pt ($X0 + $Radius) $Y0), (New-Sz $Radius $Radius), 0, $false, $script:Cw, $true, $false)
    $ctx.Close()
    $g.Freeze()
    return $g
}

# 折角（翻折到纸面上的纸背三角形），内曲线圆角 1 px。
function New-FlapGeometry {
    param([double]$X1, [double]$Y0, [double]$Fold, [double]$Radius)
    $g = New-Object System.Windows.Media.StreamGeometry
    $ctx = $g.Open()
    $ctx.BeginFigure((New-Pt ($X1 - $Fold) $Y0), $true, $true)
    $ctx.LineTo((New-Pt $X1 ($Y0 + $Fold)), $true, $false)
    $ctx.LineTo((New-Pt ($X1 - $Fold + $Radius) ($Y0 + $Fold)), $true, $false)
    $ctx.ArcTo((New-Pt ($X1 - $Fold) ($Y0 + $Fold - $Radius)), (New-Sz $Radius $Radius), 0, $false, $script:Cw, $true, $false)
    $ctx.Close()
    $g.Freeze()
    return $g
}

function New-RoundedRectGeometry {
    param([double]$X, [double]$Y, [double]$W, [double]$H, [double]$TL, [double]$TR, [double]$BR, [double]$BL)
    $g = New-Object System.Windows.Media.StreamGeometry
    $ctx = $g.Open()
    $ctx.BeginFigure((New-Pt ($X + $TL) $Y), $true, $true)
    $ctx.LineTo((New-Pt ($X + $W - $TR) $Y), $true, $false)
    if ($TR -gt 0) { $ctx.ArcTo((New-Pt ($X + $W) ($Y + $TR)), (New-Sz $TR $TR), 0, $false, $script:Cw, $true, $false) }
    $ctx.LineTo((New-Pt ($X + $W) ($Y + $H - $BR)), $true, $false)
    if ($BR -gt 0) { $ctx.ArcTo((New-Pt ($X + $W - $BR) ($Y + $H)), (New-Sz $BR $BR), 0, $false, $script:Cw, $true, $false) }
    $ctx.LineTo((New-Pt ($X + $BL) ($Y + $H)), $true, $false)
    if ($BL -gt 0) { $ctx.ArcTo((New-Pt $X ($Y + $H - $BL)), (New-Sz $BL $BL), 0, $false, $script:Cw, $true, $false) }
    $ctx.LineTo((New-Pt $X ($Y + $TL)), $true, $false)
    if ($TL -gt 0) { $ctx.ArcTo((New-Pt ($X + $TL) $Y), (New-Sz $TL $TL), 0, $false, $script:Cw, $true, $false) }
    $ctx.Close()
    $g.Freeze()
    return $g
}

# 钢笔笔尖锥头（局部坐标：+X 指向笔尖，笔尖落在 x≈28，圆头半径 0.62）。
function New-NibGeometry {
    $g = New-Object System.Windows.Media.StreamGeometry
    $ctx = $g.Open()
    $ctx.BeginFigure((New-Pt 21.6 -2.55), $true, $true)
    $ctx.BezierTo((New-Pt 24.4 -2.15), (New-Pt 26.6 -1.05), (New-Pt 27.35 -0.55), $true, $false)
    $ctx.ArcTo((New-Pt 27.35 0.55), (New-Sz 0.62 0.62), 0, $false, $script:Cw, $true, $false)
    $ctx.BezierTo((New-Pt 26.6 1.05), (New-Pt 24.4 2.15), (New-Pt 21.6 2.55), $true, $false)
    $ctx.Close()
    $g.Freeze()
    return $g
}

# ---------------------------------------------------------------------------
# 画刷与绘制工具
# ---------------------------------------------------------------------------

function ConvertTo-IconColor([string]$hex) {
    return [System.Windows.Media.ColorConverter]::ConvertFromString($hex)
}

# 扁平色标数组：#RRGGBB / #AARRGGBB 与偏移交替给出，如 @('#FDFEFF', 0.0, '#C6DDF8', 1.0)。
function New-LinearBrush([object[]]$Stops, [double]$X0, [double]$Y0, [double]$X1, [double]$Y1) {
    $b = New-Object System.Windows.Media.LinearGradientBrush
    $b.MappingMode = [System.Windows.Media.BrushMappingMode]::Absolute
    $b.StartPoint = New-Pt $X0 $Y0
    $b.EndPoint = New-Pt $X1 $Y1
    for ($i = 0; $i -lt $Stops.Count; $i += 2) {
        $b.GradientStops.Add((New-Object System.Windows.Media.GradientStop((ConvertTo-IconColor $Stops[$i]), [double]$Stops[$i + 1])))
    }
    $b.Freeze()
    return $b
}

# 圆头胶囊线：$x1..$x2 为可见范围（含两端圆头），$y 为中心线。
function Draw-Capsule($dc, [string]$hex, [double]$x1, [double]$x2, [double]$y, [double]$thickness) {
    $brush = New-Object System.Windows.Media.SolidColorBrush((ConvertTo-IconColor $hex))
    $brush.Freeze()
    $pen = New-Object System.Windows.Media.Pen($brush, $thickness)
    $pen.StartLineCap = $script:RoundCap
    $pen.EndLineCap = $script:RoundCap
    $pen.Freeze()
    $half = $thickness / 2
    $dc.DrawLine($pen, (New-Pt ($x1 + $half) $y), (New-Pt ($x2 - $half) $y))
}

# 柔和投影：轮廓填充 + 若干圈扩展描边模拟高斯衰减。
# $Layers 为"扩展半径, 不透明度"交替的扁平数组。
function Draw-SoftShadow($dc, $geometry, [double]$dx, [double]$dy, [string]$hex, [double]$baseOpacity, [object[]]$Layers) {
    $dc.PushTransform((New-Object System.Windows.Media.TranslateTransform($dx, $dy)))
    $base = New-Object System.Windows.Media.SolidColorBrush((ConvertTo-IconColor $hex))
    $base.Opacity = $baseOpacity
    $base.Freeze()
    $dc.DrawGeometry($base, $null, $geometry)
    for ($i = 0; $i -lt $Layers.Count; $i += 2) {
        $expand = [double]$Layers[$i]
        $opacity = [double]$Layers[$i + 1]
        if ($expand -le 0 -or $opacity -le 0) { continue }
        $brush = New-Object System.Windows.Media.SolidColorBrush((ConvertTo-IconColor $hex))
        $brush.Opacity = $opacity
        $brush.Freeze()
        $penWidth = [double]$expand * 2.0
        $pen = New-Object System.Windows.Media.Pen($brush, $penWidth)
        $pen.LineJoin = $script:RoundJoin
        $pen.StartLineCap = $script:RoundCap
        $pen.EndLineCap = $script:RoundCap
        $pen.Freeze()
        $dc.DrawGeometry($null, $pen, $geometry)
    }
    $dc.Pop()
}

# ---------------------------------------------------------------------------
# 图标绘制
#   Level 2：完整细节（≥ 48 px），含 4 行正文、笔夹
#   Level 1：中等细节（30–40 px），3 行正文、无笔夹
#   Level 0：小尺寸简化（≤ 24 px），2 行正文、无笔夹、笔画加粗
# ---------------------------------------------------------------------------
function Render-IconBitmap {
    param([int]$Size, [int]$Level)

    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $iconScale = $Size / 48.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($iconScale, $iconScale)))

    # 体量：设计包围盒 38.9 × 37.6（中心 23.948, 23.900）放大后居中到 48×48 网格。
    # ≤ 24 px 档用 1.14 倍（保留细边距），其余用 1.19 倍（约 46.3 × 44.7，贴合同类图标的槽位体量），
    # 避免任务栏等小尺寸里剪影显得瘦小；设计坐标保持不变。
    $contentScale = 1.19
    if ($Level -le 0) { $contentScale = 1.14 }
    $offsetX = 24.0 - 23.948 * $contentScale
    $offsetY = 24.0 - 23.900 * $contentScale
    $contentMatrix = New-Object System.Windows.Media.Matrix($contentScale, 0, 0, $contentScale, $offsetX, $offsetY)
    $dc.PushTransform((New-Object System.Windows.Media.MatrixTransform($contentMatrix)))

    # 骨架：前页 x 6.5..32.1、y 5.1..40.7；后页向左下偏移 2.0；钢笔伸至 x≈43.3。
    # 外曲线圆角 2 px / 折角内圆角 1 px 按 48 网格折算，抵消体量放大的影响。
    $x0 = 6.5; $x1 = 32.1; $y0 = 5.1; $y1 = 40.7
    $fold = 8.0; $radius = 2.0 / $contentScale; $back = 2.0
    $ext = ($x1 - $x0) * $script:Dir120X + ($y1 - $y0) * $script:Dir120Y

    $frontGeo = New-PageGeometry $x0 $y0 $x1 $y1 $fold $radius
    $backGeo = New-PageGeometry ($x0 - $back) ($y0 + $back) ($x1 - $back) ($y1 + $back) $fold $radius

    # 1) 后页：同色系蓝色衬底
    $backBrush = New-LinearBrush @('#3F9DF0', 0.0, '#1F7BD7', 0.45, '#0B5BB0', 1.0) ($x0 - $back) ($y0 + $back) (($x0 - $back) + $ext * $script:Dir120X) (($y0 + $back) + $ext * $script:Dir120Y)
    $dc.DrawGeometry($backBrush, $null, $backGeo)

    # 2) 前页投在后页上的柔和阴影 + 贴缝环境遮蔽（只落在后页内部）
    $dc.PushClip($backGeo)
    Draw-SoftShadow $dc $frontGeo 0.85 1.05 '#061C3C' 0.24 @(1.5, 0.045, 0.85, 0.05, 0.35, 0.05)
    $ambLeft = New-LinearBrush @('#73061C3C', 0.0, '#00061C3C', 1.0) $x0 24 ($x0 - 1.45) 24
    $dc.DrawRectangle($ambLeft, $null, (New-Object System.Windows.Rect(($x0 - 1.45), 0, 1.45, 48)))
    $ambBottom = New-LinearBrush @('#7A061C3C', 0.0, '#00061C3C', 1.0) 24 $y1 24 ($y1 + 1.5)
    $dc.DrawRectangle($ambBottom, $null, (New-Object System.Windows.Rect(0, $y1, 48, 1.5)))
    $dc.Pop()

    # 3) 前页：浅蓝纸面，左上亮 → 右下暗
    $pageBrush = New-LinearBrush @('#FDFEFF', 0.0, '#E8F2FD', 0.52, '#C1DAF8', 1.0) $x0 $y0 ($x0 + $ext * $script:Dir120X) ($y0 + $ext * $script:Dir120Y)
    $dc.DrawGeometry($pageBrush, $null, $frontGeo)

    # 4) 折角落在纸面上的柔和阴影（裁剪在前页内）
    $dc.PushClip($frontGeo)
    $creaseBrush = New-LinearBrush @('#381E4272', 0.0, '#001E4272', 1.0) 28 ($y0 + $fold) 28 ($y0 + $fold + 1.55)
    $dc.DrawRectangle($creaseBrush, $null, (New-Object System.Windows.Rect(($x1 - $fold - 0.3), ($y0 + $fold), ($fold + 0.3), 1.55)))
    $dc.Pop()

    # 5) 折角（翻折后的纸背）
    $flapGeo = New-FlapGeometry $x1 $y0 $fold (1.0 / $contentScale)
    $flapExt = $fold * $script:Dir120X + $fold * $script:Dir120Y
    $flapBrush = New-LinearBrush @('#D8E9FC', 0.0, '#AECBF0', 0.55, '#96B8E6', 1.0) ($x1 - $fold) $y0 (($x1 - $fold) + $flapExt * $script:Dir120X) ($y0 + $flapExt * $script:Dir120Y)
    $dc.DrawGeometry($flapBrush, $null, $flapGeo)

    # 6) 纸面文字行：深蓝标题、浅灰蓝正文、亮蓝书写行
    if ($Level -ge 2) {
        Draw-Capsule $dc '#1B3F70' 11.9 22.0 15.9 2.5
        Draw-Capsule $dc '#7FA3CE' 11.9 28.2 20.9 1.8
        Draw-Capsule $dc '#7FA3CE' 11.9 24.3 25.2 1.8
        Draw-Capsule $dc '#7FA3CE' 11.9 21.0 29.5 1.8
        Draw-Capsule $dc '#1B7FE0' 11.9 22.4 33.7 2.3
    } elseif ($Level -ge 1) {
        Draw-Capsule $dc '#1B3F70' 11.9 22.0 16.0 2.6
        Draw-Capsule $dc '#6E95C6' 11.9 28.0 21.2 2.0
        Draw-Capsule $dc '#6E95C6' 11.9 24.2 25.6 2.0
        Draw-Capsule $dc '#1B7FE0' 11.9 22.4 33.7 2.5
    } else {
        Draw-Capsule $dc '#1B3F70' 12.1 22.0 16.4 2.9
        Draw-Capsule $dc '#648CBF' 12.1 27.4 21.8 2.3
        Draw-Capsule $dc '#1B7FE0' 12.1 22.4 33.7 2.7
    }

    # 7) 钢笔：局部坐标 +X 由笔尾指向笔尖，旋转 135° 后笔尖落在书写行末端
    $tipX = 22.85; $tipY = 33.7; $penLength = 28.0; $inv = 0.70710678
    $bx = $tipX + $penLength * $inv
    $by = $tipY - $penLength * $inv
    $penMatrix = New-Object System.Windows.Media.Matrix(-0.70710678, 0.70710678, -0.70710678, -0.70710678, $bx, $by)
    $penTransform = New-Object System.Windows.Media.MatrixTransform($penMatrix)

    $barrelGeo = New-RoundedRectGeometry 0 -2.55 20.9 5.1 2.55 0.5 0.5 2.55
    $collarGeo = New-RoundedRectGeometry 19.9 -2.9 2.0 5.8 0.7 0.7 0.7 0.7
    $nibGeo = New-NibGeometry
    $clipGeo = $null
    if ($Level -ge 2) { $clipGeo = New-RoundedRectGeometry 2.9 2.1 8.8 1.15 0.575 0.575 0.575 0.575 }

    # 投影：笔的并集轮廓投在纸面上（裁剪到前页，不溢出透明背景）
    $silhouette = [System.Windows.Media.Geometry]::Combine($barrelGeo, $collarGeo, [System.Windows.Media.GeometryCombineMode]::Union, $null)
    $silhouette = [System.Windows.Media.Geometry]::Combine($silhouette, $nibGeo, [System.Windows.Media.GeometryCombineMode]::Union, $null)
    if ($null -ne $clipGeo) {
        $silhouette = [System.Windows.Media.Geometry]::Combine($silhouette, $clipGeo, [System.Windows.Media.GeometryCombineMode]::Union, $null)
    }
    $silhouette.Transform = $penTransform
    $dc.PushClip($frontGeo)
    Draw-SoftShadow $dc $silhouette 0.95 1.1 '#0B2347' 0.16 @(1.5, 0.035, 0.85, 0.045, 0.35, 0.05)
    $dc.Pop()

    # 笔身：沿垂直于笔轴方向由左上亮到右下暗；笔尖锥头沿轴向加深
    $dc.PushTransform($penTransform)
    $barrelBrush = New-LinearBrush @('#75C6FF', 0.0, '#2C91E9', 0.45, '#0A55A6', 1.0) 10 3.2 10 -3.2
    $dc.DrawGeometry($barrelBrush, $null, $barrelGeo)
    if ($null -ne $clipGeo) {
        $clipBrush = New-LinearBrush @('#266DB7', 0.0, '#0C4080', 1.0) 2.9 3.25 11.7 2.1
        $dc.DrawGeometry($clipBrush, $null, $clipGeo)
    }
    $collarBrush = New-LinearBrush @('#FFFFFF', 0.0, '#D6E7FA', 0.5, '#B2D0F2', 1.0) 20.9 3.2 20.9 -3.2
    $dc.DrawGeometry($collarBrush, $null, $collarGeo)
    $nibBrush = New-LinearBrush @('#3D7CBE', 0.0, '#1E4F88', 0.5, '#0B2A50', 1.0) 21.5 0 28.0 0
    $dc.DrawGeometry($nibBrush, $null, $nibGeo)
    $dc.Pop()

    $dc.Pop()
    $dc.Pop()
    $dc.Close()

    $raster = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($Size, $Size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $raster.Render($dv)
    return $raster
}

# ---------------------------------------------------------------------------
# 编码：PNG / ICO（< 256 px 用 32 位 DIB + AND 掩码，256 px 用 PNG 压缩条目）
# ---------------------------------------------------------------------------

function Get-PngBytes($source) {
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($source))
    $ms = New-Object System.IO.MemoryStream
    $encoder.Save($ms)
    return $ms.ToArray()
}

function Get-DibBytes($raster, [int]$Size) {
    $straight = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap($raster, [System.Windows.Media.PixelFormats]::Bgra32, $null, 0.0)
    $stride = $Size * 4
    $pixels = New-Object byte[] ($stride * $Size)
    $straight.CopyPixels($pixels, $stride, 0)
    $maskStride = [int]([math]::Floor(($Size + 31) / 32) * 4)
    $mask = New-Object byte[] ($maskStride * $Size)

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint32]40)                       # biSize
    $bw.Write([int32]$Size)                     # biWidth
    $bw.Write([int32]($Size * 2))               # biHeight（含 AND 掩码）
    $bw.Write([uint16]1)                        # biPlanes
    $bw.Write([uint16]32)                       # biBitCount
    $bw.Write([uint32]0)                        # biCompression = BI_RGB
    $bw.Write([uint32]($stride * $Size + $mask.Length))
    $bw.Write([int32]0); $bw.Write([int32]0)
    $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $Size - 1; $y -ge 0; $y--) {      # 自下而上
        $bw.Write($pixels, $y * $stride, $stride)
    }
    $bw.Write($mask, 0, $mask.Length)
    $bw.Flush()
    return $ms.ToArray()
}

function Write-IcoFile([string]$Path, [object[]]$Entries) {
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$Entries.Count)
    $offset = 6 + 16 * $Entries.Count
    foreach ($entry in $Entries) {
        $dim = if ($entry.Size -ge 256) { [byte]0 } else { [byte]$entry.Size }
        $bw.Write($dim); $bw.Write($dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$entry.Data.Length); $bw.Write([uint32]$offset)
        $offset += $entry.Data.Length
    }
    foreach ($entry in $Entries) { $bw.Write($entry.Data, 0, $entry.Data.Length) }
    $bw.Flush()
    [System.IO.File]::WriteAllBytes($Path, $ms.ToArray())
}

# ---------------------------------------------------------------------------
# 预览图：明 / 暗 / 强调色背景上的大图、各实际尺寸与小尺寸像素放大
# ---------------------------------------------------------------------------

function Write-PreviewSheet([hashtable]$Icons, [string]$Path) {
    Add-Type -AssemblyName System.Drawing
    $sheetW = 1180; $sheetH = 1000
    $sheet = New-Object System.Drawing.Bitmap($sheetW, $sheetH)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

    $palette = @(
        @{ Bg = [System.Drawing.Color]::FromArgb(255, 243, 243, 243); Fg = [System.Drawing.Color]::FromArgb(255, 96, 96, 96); Name = 'light' },
        @{ Bg = [System.Drawing.Color]::FromArgb(255, 32, 32, 32);    Fg = [System.Drawing.Color]::FromArgb(255, 224, 224, 224); Name = 'dark' },
        @{ Bg = [System.Drawing.Color]::FromArgb(255, 0, 103, 192);   Fg = [System.Drawing.Color]::FromArgb(255, 235, 244, 252); Name = 'accent' }
    )
    $font = [System.Drawing.Font]::new('Segoe UI', [single]8.5)

    # 行 A：256 px 大图（明 / 暗 / 强调色）
    for ($i = 0; $i -lt 3; $i++) {
        $cellX = 10 + $i * 390
        $bg = New-Object System.Drawing.SolidBrush($palette[$i].Bg)
        $g.FillRectangle($bg, $cellX, 10, 380, 290)
        $iconX = $cellX + 62
        $g.DrawImage($Icons[256], (New-Object System.Drawing.Rectangle($iconX, 22, 256, 256)))
        $fg = New-Object System.Drawing.SolidBrush($palette[$i].Fg)
        $g.DrawString("256 px · $($palette[$i].name)", $font, $fg, $cellX + 12, 12)
    }

    # 行 B：实际尺寸（96 → 16）
    $actualSizes = @(96, 64, 48, 40, 32, 30, 24, 20, 16)
    for ($i = 0; $i -lt 3; $i++) {
        $bandY = 310 + $i * 112
        $bg = New-Object System.Drawing.SolidBrush($palette[$i].Bg)
        $g.FillRectangle($bg, 10, $bandY, 1160, 104)
        $fg = New-Object System.Drawing.SolidBrush($palette[$i].Fg)
        $g.DrawString("actual · $($palette[$i].Name)", $font, $fg, 18, $bandY + 6)
        $x = 190
        foreach ($size in $actualSizes) {
            $bmp = $Icons[$size]
            $y = $bandY + 14 + [int]((72 - $size) / 2)
            $g.DrawImage($bmp, (New-Object System.Drawing.Rectangle($x, $y, $size, $size)))
            $g.DrawString([string]$size, $font, $fg, $x, $bandY + 86)
            $x += [math]::Max($size + 18, 62)
        }
    }

    # 行 C：小尺寸最近邻放大（检查像素对齐与可读性）
    $zoom = @(@{ Size = 16; Factor = 8 }, @{ Size = 24; Factor = 6 }, @{ Size = 32; Factor = 5 }, @{ Size = 48; Factor = 3 }, @{ Size = 64; Factor = 2 })
    for ($i = 0; $i -lt 2; $i++) {
        $bandY = 656 + $i * 170
        $bg = New-Object System.Drawing.SolidBrush($palette[$i].Bg)
        $g.FillRectangle($bg, 10, $bandY, 1160, 162)
        $fg = New-Object System.Drawing.SolidBrush($palette[$i].Fg)
        $g.DrawString("zoomed (nearest) · $($palette[$i].Name)", $font, $fg, 18, $bandY + 6)
        $total = 0
        foreach ($z in $zoom) { $total += $z.Size * $z.Factor + 28 }
        $x = 10 + [int]((1160 - ($total - 28)) / 2)
        foreach ($z in $zoom) {
            $px = $z.Size * $z.Factor
            $zoomY = $bandY + 30
            $g.DrawImage($Icons[$z.Size], (New-Object System.Drawing.Rectangle($x, $zoomY, $px, $px)))
            $g.DrawString("$($z.Size)px ×$($z.Factor)", $font, $fg, $x, $bandY + 132)
            $x += $px + 28
        }
    }

    $g.Dispose()
    $sheet.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
}

# ---------------------------------------------------------------------------
# 主流程
# ---------------------------------------------------------------------------

$outputDir = [System.IO.Path]::GetFullPath($ResourcesDirectory)
if (-not (Test-Path -LiteralPath $outputDir)) { New-Item -ItemType Directory -Path $outputDir -Force | Out-Null }

$plan = @(
    @{ Size = 16; Level = 0 }, @{ Size = 20; Level = 0 }, @{ Size = 24; Level = 0 },
    @{ Size = 30; Level = 1 }, @{ Size = 32; Level = 1 }, @{ Size = 36; Level = 1 }, @{ Size = 40; Level = 1 },
    @{ Size = 48; Level = 2 }, @{ Size = 60; Level = 2 }, @{ Size = 64; Level = 2 }, @{ Size = 72; Level = 2 },
    @{ Size = 80; Level = 2 }, @{ Size = 96; Level = 2 }, @{ Size = 128; Level = 2 }, @{ Size = 256; Level = 2 }
)

$entries = New-Object System.Collections.ArrayList
$png256 = $null
$previewIcons = @{}
$streams = New-Object System.Collections.ArrayList

foreach ($item in $plan) {
    $size = [int]$item.Size
    $raster = Render-IconBitmap $size ([int]$item.Level)
    $png = Get-PngBytes $raster
    if ($size -eq 256) {
        $png256 = $png
        $data = $png
    } else {
        $data = Get-DibBytes $raster $size
    }
    [void]$entries.Add(@{ Size = $size; Data = $data })

    if ($PreviewPath -ne '') {
        Add-Type -AssemblyName System.Drawing
        $ms = New-Object System.IO.MemoryStream(,$png)
        [void]$streams.Add($ms)
        $img = [System.Drawing.Image]::FromStream($ms)
        $previewIcons[$size] = New-Object System.Drawing.Bitmap($img)
        $img.Dispose()
    }
}

$pngPath = Join-Path $outputDir 'AppIcon.png'
$icoPath = Join-Path $outputDir 'AppIcon.ico'
[System.IO.File]::WriteAllBytes($pngPath, $png256)
Write-IcoFile -Path $icoPath -Entries @($entries)

if ($PreviewPath -ne '') {
    $previewFull = [System.IO.Path]::GetFullPath($PreviewPath)
    $previewDir = Split-Path -Parent $previewFull
    if ($previewDir -and -not (Test-Path -LiteralPath $previewDir)) { New-Item -ItemType Directory -Path $previewDir -Force | Out-Null }
    Write-PreviewSheet -Icons $previewIcons -Path $previewFull
    foreach ($bmp in $previewIcons.Values) { $bmp.Dispose() }
    foreach ($ms in $streams) { $ms.Dispose() }
    Write-Host "Preview: $previewFull"
}

Write-Host ("AppIcon.png : {0} bytes (256 px)" -f (Get-Item -LiteralPath $pngPath).Length)
Write-Host ("AppIcon.ico : {0} bytes ({1} sizes: {2})" -f (Get-Item -LiteralPath $icoPath).Length, $entries.Count, (($entries | ForEach-Object { $_.Size }) -join ', '))
