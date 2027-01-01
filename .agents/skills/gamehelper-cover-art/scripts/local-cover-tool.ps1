<#
.SYNOPSIS
    Install and validate local covers for games without a Steam store page.

.DESCRIPTION
    The desktop client falls back to the data directory when a game has no Steam
    identity (see docs/guides/game-library.md):
      covers\<dataKey>.jpg|jpeg|png          vertical poster used by the library card
      covers\<dataKey>.banner.jpg|jpeg|png   wide image used by continue-journey, the
                                             detail card and console mode

    A game with a poster but no banner still counts as "missing a poster" in the
    desktop dialog (LibraryViewModel.MissingPosters checks ArtworkIsCover plus a
    non-null BannerArtwork), so a complete manual match installs both files.

    Actions:
      Install  download (or copy) an image, validate it, write covers\<key>.jpg and
               generate covers\<key>.banner.jpg from that same art
      Banner   regenerate only covers\<key>.banner.jpg from the installed poster
      Check    report decode/size/aspect facts for both files and pass/fail

    Hard limits come from GameHelper.Desktop\LocalGameArtwork: file <= 5 MiB, both
    edges 200-8192 px, image must decode. Poster slots crop to 2:3 with a cover fit,
    banner slots require width >= height.

.EXAMPLE
    powershell -NoProfile -File local-cover-tool.ps1 -Action Install -DataKey cadence `
        -ImageUrl https://images.igdb.com/igdb/image/upload/t_original/cob88s.jpg

.EXAMPLE
    powershell -NoProfile -File local-cover-tool.ps1 -Action Check -DataKey cadence
#>
[CmdletBinding()]
param(
    [ValidateSet('Install', 'Banner', 'Check')]
    [string]$Action = 'Check',
    [string]$DataKey,
    [string]$ImageUrl,
    [string]$Source,
    [int]$BannerWidth = 1920,
    [int]$BannerHeight = 1080,
    [string]$ConfigPath = (Join-Path $env:APPDATA 'GameHelper\config.yml')
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
Add-Type -AssemblyName System.Drawing
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$limits = @{ MaxBytes = 5MB; MinEdge = 200; MaxEdge = 8192 }
$dataDir = Split-Path -Parent ([IO.Path]::GetFullPath($ConfigPath))
$coversDir = Join-Path $dataDir 'covers'

function Assert-DataKey([string]$key) {
    # Mirrors LocalCoverPaths: the client only looks up plain slugs, so anything else
    # silently never shows up.
    if ([string]::IsNullOrWhiteSpace($key)) { throw 'DataKey is required.' }
    if ($key -notmatch '^[A-Za-z0-9_-]+$') { throw "DataKey '$key' is not a plain slug (letters, digits, '-' or '_')." }
}

function Get-CoverPath([string]$key, [string]$suffix = '') {
    foreach ($ext in @('jpg', 'jpeg', 'png')) {
        $path = Join-Path $coversDir ($key + $suffix + '.' + $ext)
        if (Test-Path -LiteralPath $path) { return $path }
    }
    return $null
}

function Get-ImageFacts([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path)) { return $null }
    $file = Get-Item -LiteralPath $path
    $image = $null
    try {
        $image = [System.Drawing.Image]::FromFile($path)
        return [pscustomobject]@{
            Path = $path
            Bytes = $file.Length
            Width = $image.Width
            Height = $image.Height
        }
    }
    catch { return [pscustomobject]@{ Path = $path; Bytes = $file.Length; Width = 0; Height = 0; Unreadable = $true } }
    finally { if ($null -ne $image) { $image.Dispose() } }
}

function Test-PosterFacts($facts) {
    $problems = @()
    if ($null -eq $facts) { return @('missing file') }
    if ($facts.Unreadable) { $problems += 'cannot decode (LocalGameArtwork rejects it)' }
    elseif ($facts.Width -lt $limits.MinEdge -or $facts.Height -lt $limits.MinEdge) { $problems += "edges below $($limits.MinEdge)px" }
    elseif ($facts.Width -gt $limits.MaxEdge -or $facts.Height -gt $limits.MaxEdge) { $problems += "edges above $($limits.MaxEdge)px" }
    if ($facts.Bytes -gt $limits.MaxBytes) { $problems += 'larger than 5 MiB' }
    return $problems
}

function Save-JpegFrom([System.Drawing.Image]$image, [int]$width, [int]$height, [string]$path) {
    # Explicit ::new() calls: "New-Object Type($a - 3, ...)" is parsed in argument mode,
    # which splits the subtraction into separate constructor arguments.
    $bitmap = [System.Drawing.Bitmap]::new($width, $height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        # Fit the art to full height, then fill the side gutters with the art's own edge
        # colours so the vertical gradient continues. A blurred-and-darkened copy of the
        # whole art as backdrop is the common alternative and looks wrong - it outlines the
        # pasted rectangle.
        $scale = $height / $image.Height
        $fitWidth = [int][Math]::Round($image.Width * $scale)
        $offset = [int][Math]::Floor(($width - $fitWidth) / 2)
        $destHeight = [int][Math]::Round($image.Height * $scale)
        $graphics.DrawImage($image, [System.Drawing.Rectangle]::new($offset, 0, $fitWidth, $destHeight))
        # Fill the gutters from the art's own edge pixels, read back after compositing. Any
        # fixed source column ends up 5-13 levels off the rendered edge (GDI+ resamples the
        # art and the stretched column differently), which shows as a faint box around the
        # art; copying the rendered edge makes the boundary exact.
        if ($offset -gt 0) {
            $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::Black)
            try {
                $rightWidth = $width - $offset - $fitWidth
                for ($y = 0; $y -lt $height; $y++) {
                    $brush.Color = $bitmap.GetPixel($offset, $y)
                    $graphics.FillRectangle($brush, 0, $y, $offset, 1)
                    $brush.Color = $bitmap.GetPixel($offset + $fitWidth - 1, $y)
                    if ($rightWidth -gt 0) { $graphics.FillRectangle($brush, ($offset + $fitWidth), $y, $rightWidth, 1) }
                }
            }
            finally { $brush.Dispose() }
        }

        $encoder = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
        $parameters = [System.Drawing.Imaging.EncoderParameters]::new(1)
        $parameters.Param[0] = [System.Drawing.Imaging.EncoderParameter]::new([System.Drawing.Imaging.Encoder]::Quality, [int64]92)
        $temp = $path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
        $bitmap.Save($temp, $encoder, $parameters)
        Move-Item -LiteralPath $temp -Destination $path -Force
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Get-VisibleWidthPercent([int]$posterWidth, [int]$posterHeight) {
    # 164x246 card: cover fit scales by max(), so the visible width of the source is
    # posterHeight * 2/3 (everything wider gets cropped away).
    if ($posterWidth -le 0) { return 0 }
    $visible = $posterHeight * 2.0 / 3.0
    return [int][Math]::Round(100.0 * [Math]::Min(1.0, $visible / $posterWidth))
}

try {
switch ($Action) {
    'Install' {
        Assert-DataKey $DataKey
        if (-not $ImageUrl -and -not $Source) { throw 'Install needs -ImageUrl or -Source.' }
        if (-not (Test-Path -LiteralPath $coversDir)) { New-Item -ItemType Directory -Path $coversDir -Force | Out-Null }

        $tempFile = Join-Path ([IO.Path]::GetTempPath()) ('cover-' + [guid]::NewGuid().ToString('N') + '.img')
        try {
            if ($ImageUrl) {
                $client = New-Object Net.WebClient
                $client.Headers.Add('User-Agent', 'Mozilla/5.0')
                $client.DownloadFile($ImageUrl, $tempFile)
            }
            else {
                if (-not (Test-Path -LiteralPath $Source)) { throw "Source not found: $Source" }
                Copy-Item -LiteralPath $Source -Destination $tempFile -Force
            }

            $image = [System.Drawing.Image]::FromFile($tempFile)
            try {
                $posterPath = Join-Path $coversDir ($DataKey + '.jpg')
                $bytes = [IO.File]::ReadAllBytes($tempFile)
                $isJpeg = $bytes.Length -gt 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8
                if ($isJpeg -and $bytes.Length -le $limits.MaxBytes) {
                    # Re-encoding an already-final JPEG only loses quality, so keep the bytes.
                    Copy-Item -LiteralPath $tempFile -Destination $posterPath -Force
                }
                else {
                    Save-JpegFrom $image $image.Width $image.Height ($posterPath + '.new')
                    Move-Item -LiteralPath ($posterPath + '.new') -Destination $posterPath -Force
                }
                Save-JpegFrom $image $BannerWidth $BannerHeight (Join-Path $coversDir ($DataKey + '.banner.jpg'))
                Write-Output ("poster {0}x{1} -> {2}" -f $image.Width, $image.Height, $posterPath)
                Write-Output ("banner {0}x{1} -> {2}" -f $BannerWidth, $BannerHeight, (Join-Path $coversDir ($DataKey + '.banner.jpg')))
            }
            finally { $image.Dispose() }
        }
        finally { if (Test-Path -LiteralPath $tempFile) { Remove-Item -LiteralPath $tempFile -Force } }

        Write-Output ''
        & $PSCommandPath -Action Check -DataKey $DataKey -ConfigPath $ConfigPath
    }

    'Banner' {
        Assert-DataKey $DataKey
        $poster = Get-CoverPath $DataKey
        if (-not $poster) { throw "No poster installed for '$DataKey' (covers\$DataKey.jpg)." }
        $image = [System.Drawing.Image]::FromFile($poster)
        try { Save-JpegFrom $image $BannerWidth $BannerHeight (Join-Path $coversDir ($DataKey + '.banner.jpg')) }
        finally { $image.Dispose() }
        Write-Output ("banner {0}x{1} -> {2}" -f $BannerWidth, $BannerHeight, (Join-Path $coversDir ($DataKey + '.banner.jpg')))
        & $PSCommandPath -Action Check -DataKey $DataKey -ConfigPath $ConfigPath
    }

    'Check' {
        Assert-DataKey $DataKey
        if (-not (Test-Path -LiteralPath $coversDir)) { Write-Output "no covers directory: $coversDir"; break }
        $failed = $false

        $poster = Get-ImageFacts (Get-CoverPath $DataKey)
        $posterProblems = Test-PosterFacts $poster
        if ($null -eq $poster) { Write-Output "poster  MISSING  $DataKey.*"; $failed = $true }
        else {
            $visible = Get-VisibleWidthPercent $poster.Width $poster.Height
            $detail = '{0}  {1}x{2}  {3:N0} KiB  visible-in-2:3-card {4}%' -f 'poster ', $poster.Width, $poster.Height, ($poster.Bytes / 1KB), $visible
            if ($posterProblems.Count -gt 0) { Write-Output ("FAIL  " + $detail + '  <- ' + ($posterProblems -join '; ')); $failed = $true }
            else { Write-Output ("PASS  " + $detail) }
        }

        $banner = Get-ImageFacts (Get-CoverPath $DataKey '.banner')
        $bannerProblems = Test-PosterFacts $banner
        if ($null -eq $banner) { Write-Output "FAIL  banner  MISSING  $DataKey.banner.*"; $failed = $true }
        else {
            if ($bannerProblems.Count -eq 0 -and -not ($banner.Width -ge $limits.MinEdge -and $banner.Width -ge $banner.Height)) { $bannerProblems += 'not wide (IsWideBannerImage needs width >= height)' }
            $detail = '{0}  {1}x{2}  {3:N0} KiB' -f 'banner', $banner.Width, $banner.Height, ($banner.Bytes / 1KB)
            if ($bannerProblems.Count -gt 0) { Write-Output ("FAIL  " + $detail + '  <- ' + ($bannerProblems -join '; ')); $failed = $true }
            else { Write-Output ("PASS  " + $detail) }
        }

        if ($failed) { Write-Output ''; Write-Output 'The game stays in the desktop "missing posters" list until both files pass.' }
        else { Write-Output ''; Write-Output 'Reload the library window (refresh button) to show the new art; no host restart needed.' }
    }
}

}
catch {
    Write-Output ("ERROR: " + $_.Exception.Message)
    exit 1
}
