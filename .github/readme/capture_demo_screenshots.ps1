# Generates every screenshot used in README.md, next to this script.
#   .\capture_demo_screenshots.ps1                           all of them (about 10 minutes)
#   .\capture_demo_screenshots.ps1 -Only cinematic,overlay   only the files whose name contains one of these
# Build and deploy the mod first. The game must be installed in the folder that contains this repository, or be
# given with -GameDir. It needs the two custom songs below, a DTXMania skin set in VirtualScreen.Path and some custom
# avatars. SteamVR and the headset are not used, and the ini is not modified.
param([string[]]$Only = @(), [string]$GameDir = (Join-Path $PSScriptRoot '..\..\..'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$GameDir = (Resolve-Path $GameDir).Path
$temp = Join-Path $env:TEMP 'beatarenhax-screenshots'
$noSongs = Join-Path $temp 'no-songs'
$null = New-Item -ItemType Directory -Force $noSongs
$original = '47'                              # Fuego -GITADORA EDITION-
$custom = 'Ave Mujica - Ave Mujica'           # Part of the song folder. Has four difficulties and a video
$busySong = 'ASH WORLD'
$maximumWidth = 2560
$jpegQuality = 90

$common = '--volume 0 --do-not-focus-window --enable-console false --quit-after-screenshot ' +
    '--setting Spectator.Width=1920 --setting Spectator.Height=1080 --setting CustomSongs.TemplateSong=fuego'
$lobby = '--scene lobby --player-pose 0,1.35,0,0,0'
$noPlayer = '--hide-player --setting CustomAvatars.Enable=0'
# The whole wheel from behind and above, with the player in the middle.
$wheel = "$lobby --state song_wheel --screenshot-at 2 --camera 0,1.5,-2.1,0,40,43"
$vanillaWheel = "--setting `"CustomSongs.Path=$noSongs`" --setting CustomSongs.DisplayFolderPicker=0 --setting SongSelect.ShowStats=0 " +
    '--setting SongSelect.SongWheelForwardOnly=0 --setting SongSelect.SongWheelColumns=9 --setting SongSelect.SongWheelDistanceScale=1'
$panel = "$lobby $noPlayer --state song_panel --screenshot-at 2 --camera 0,0,0,0,17,42"
$play = '--scene performance --difficulty 1 --player-pose 0,1.2,0,0,12'
$notes = '--setting VirtualScreen.Enable=0 --setting Spectator.CinematicGameplay=0'
$first = '--setting Spectator.ThirdPerson=0 --setting Spectator.Overlay=0'
$good = "$play --song $original --screenshot-at 6.87 --hit-offset -100 --camera 0,0,0.2,0,4,45 $notes $first"
# A moment with notes in every lane, the pedals included: they are bound so that they are not drawn as automatic notes.
$busy = "--scene performance --song `"$busySong`" --difficulty 2 --screenshot-at 7.1 --player-pose 0,1.2,0,0,12 --camera 0,0,0.15,0,4,56 $notes $first " +
    '--setting CustomSongs.LoadVideos=0 --setting Pedals.LeftPedalEnable=1 --setting Pedals.LeftPedalKey=left --setting Pedals.RightPedalEnable=1 --setting Pedals.RightPedalKey=right'
$cinematic = "$play --song $original --setting VirtualScreen.Enable=0 --setting Spectator.Overlay=0 --setting Spectator.CinematicGameplay=1 --setting Spectator.CinematicCameraTypes="

# File name, then a caption and the game flags for each shot in it. Two shots are put side by side, four in a 2x2 grid.
$pictures = @(
    @('compare-arcwheel',
        ('Default song wheel: 360 degrees around you', "$wheel $vanillaWheel"),
        ('BEAT ARENHAX: in front of you, with the folder picker', $wheel)),
    @('compare-4_difficulties',
        ('Original song', "$panel --song $original"),
        ('Custom song', "$panel --song `"$custom`" --difficulty 0")),
    @('compare-fastslow',
        ('GOOD', "$good --setting Game.DisplayFastSlow=0"),
        ('GOOD with FAST/SLOW', "$good --setting Game.DisplayFastSlow=1")),
    @('compare-virtual_screen',
        ('Original 3D notes', $busy),
        ('DTXMania flat screen', "$busy --setting VirtualScreen.Enable=1 --setting Spectator.ShowVirtualScreen=1")),
    @('compare-3rd_person',
        ('First person spectator view', "$play --song $original --screenshot-at 9 $notes $first"),
        ('Third person spectator view', "$play --song $original --screenshot-at 9 $notes --setting Spectator.ThirdPerson=1 --setting Spectator.Overlay=0")),
    @('cinematic_camera',
        ('', "${cinematic}ArcUp --screenshot-at 8"),
        ('', "${cinematic}High --screenshot-at 9"),
        ('', "${cinematic}BackLeft --screenshot-at 7"),
        ('', "${cinematic}NpcFirstPerson --screenshot-at 10")),
    @('overlay',
        ('', "$play --song `"$custom`" --screenshot-at 20 $notes --setting Spectator.ThirdPerson=1 --setting Spectator.Overlay=1")),
    @('custom_avatar_picker',
        ('', "$lobby --hide-player --state avatar_picker --screenshot-at 6 --camera 0.2,0,-0.1,31,15,50"))
)

function Save-Shot([string]$path, [string]$flags) {
    # One game at a time; never stop a game this script did not start.
    while (Get-Process beatarena -ErrorAction SilentlyContinue) { Start-Sleep 3 }
    if (Test-Path $path) { Remove-Item $path }
    $game = Start-Process (Join-Path $GameDir 'beatarena.exe') -ArgumentList "$common $flags --screenshot `"$path`"" -WorkingDirectory $GameDir -PassThru
    if (-not $game.WaitForExit(90000)) { Stop-Process -Id $game.Id }
    if (-not (Test-Path $path)) { throw "The screenshot was not saved, see BepInEx\LogOutput.log. Flags: $flags" }
}

function Save-Picture([string]$name, $shots, [string[]]$files) {
    $images = @($files | ForEach-Object { [Drawing.Image]::FromFile($_) })
    $columns = [Math]::Min(2, $images.Count)
    $rows = $images.Count / $columns
    $gap = 12; $w = $images[0].Width; $h = $images[0].Height
    $bar = if ($shots[0][0]) { 72 } else { 0 }
    $fullWidth = $w * $columns + $gap * ($columns - 1)
    $fullHeight = ($h + $bar) * $rows + $gap * ($rows - 1)
    $scale = [Math]::Min(1.0, $maximumWidth / $fullWidth)
    $sheet = [Drawing.Bitmap]::new([int]($fullWidth * $scale), [int]($fullHeight * $scale))
    $graphics = [Drawing.Graphics]::FromImage($sheet)
    $font = [Drawing.Font]::new('Segoe UI Semibold', 38, [Drawing.GraphicsUnit]::Pixel)
    $format = [Drawing.StringFormat]::new()
    $format.Alignment = $format.LineAlignment = 'Center'
    $options = [Drawing.Imaging.EncoderParameters]::new(1)
    $options.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality, [long]$jpegQuality)
    $jpeg = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    try {
        $graphics.Clear([Drawing.Color]::FromArgb(18, 18, 22))
        $graphics.InterpolationMode = 'HighQualityBicubic'
        $graphics.PixelOffsetMode = 'HighQuality'
        $graphics.TextRenderingHint = 'AntiAlias'
        $graphics.ScaleTransform($scale, $scale)
        for ($i = 0; $i -lt $images.Count; $i++) {
            $x = ($i % $columns) * ($w + $gap); $y = [Math]::Floor($i / $columns) * ($h + $bar + $gap)
            $graphics.DrawImage($images[$i], $x, $y + $bar, $w, $h)
            if ($bar) { $graphics.DrawString($shots[$i][0], $font, [Drawing.Brushes]::White, [Drawing.RectangleF]::new($x, $y, $w, $bar), $format) }
        }
        $sheet.Save((Join-Path $PSScriptRoot "$name.jpg"), $jpeg, $options)
    }
    finally { $options.Dispose(); $font.Dispose(); $format.Dispose(); $graphics.Dispose(); $sheet.Dispose(); $images | ForEach-Object { $_.Dispose() } }
}

foreach ($picture in $pictures) {
    $name = $picture[0]
    if ($Only -and -not ($Only | Where-Object { $name.Contains($_) })) { continue }
    $shots = @($picture | Select-Object -Skip 1)
    $files = @()
    for ($i = 0; $i -lt $shots.Count; $i++) {
        $file = Join-Path $temp "$name-$($i + 1).png"
        # Another game started at the same moment can break a launch, so each shot gets a second try.
        try { Save-Shot $file $shots[$i][1] }
        catch { Write-Warning $_; Save-Shot $file $shots[$i][1] }
        $files += $file
    }
    Save-Picture $name $shots $files
    $files | Remove-Item
    "$name.jpg"
}
