# Draw the app's original waveform mark as a multi-resolution Windows icon.
Add-Type -AssemblyName System.Drawing
$dir = Join-Path $PSScriptRoot '..\src\Assets'
New-Item -Path $dir -ItemType Directory -Force | Out-Null
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16*$sizes.Count
$parts = @()
foreach ($s in $sizes) {
    $bm = [Drawing.Bitmap]::new($s,$s)
    $g = [Drawing.Graphics]::FromImage($bm)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform(($s/100.0),($s/100.0))
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(1,1,52,52,180,90)
    $path.AddArc(47,1,52,52,270,90)
    $path.AddArc(47,47,52,52,0,90)
    $path.AddArc(1,47,52,52,90,90)
    $path.CloseFigure()
    $fill = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,100,100),[Drawing.Color]::FromArgb(68,166,255),[Drawing.Color]::FromArgb(85,50,236),60.0)
    $g.FillPath($fill,$path)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White,10.0)
    $pen.StartCap = $pen.EndCap = 'Round'
    $g.DrawLine($pen,21,47,21,56)
    $g.DrawLine($pen,36,32,36,65)
    $g.DrawLine($pen,51,43,51,76)
    $g.DrawLine($pen,66,23,66,56)
    $pen.Color = [Drawing.Color]::FromArgb(128,248,242)
    $g.DrawLine($pen,81,35,81,44)
    $bs = [IO.MemoryStream]::new()
    $bm.Save($bs,[Drawing.Imaging.ImageFormat]::Png)
    $writer.Write([byte]($s%256))
    $writer.Write([byte]($s%256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$bs.Length)
    $writer.Write([int]$offset)
    $offset += $bs.Length
    $parts += ,$bs.ToArray()
    $bs.Dispose()
    $pen.Dispose()
    $fill.Dispose()
    $path.Dispose()
    $g.Dispose()
    $bm.Dispose()
}
foreach($bytes in $parts){ $writer.Write([byte[]]$bytes) }
[IO.File]::WriteAllBytes((Join-Path $dir 'VoxFloat.ico'),$stream.ToArray())
$writer.Dispose()
$stream.Dispose()
