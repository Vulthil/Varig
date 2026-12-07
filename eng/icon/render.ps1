# Renders eng/icon/Varig.svg to the PNG files that the repository uses:
#   Varig.png                The package icon and the README image (512 x 512).
#   docs/images/logo.png     The docs navbar logo (512 x 512; the docs CSS scales it down).
#   docs/images/favicon.ico  The docs favicon: a 32 x 32 PNG, which browsers accept under the .ico name.
#
# Microsoft Edge draws the SVG in headless mode, so no image tool needs to be installed. Run it from any folder:
#   pwsh ./eng/icon/render.ps1

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) {
    throw 'Microsoft Edge was not found.'
}

$workFolder = Join-Path ([System.IO.Path]::GetTempPath()) "varig-icon-$([guid]::NewGuid())"
New-Item -ItemType Directory -Path $workFolder | Out-Null
try {
    Copy-Item (Join-Path $PSScriptRoot 'Varig.svg') $workFolder
    Set-Content -Path (Join-Path $workFolder 'render.html') -NoNewline -Value @'
<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}img{display:block}</style></head>
<body><img src="Varig.svg" width="512" height="512"></body></html>
'@
    $pageUrl = 'file:///' + ((Join-Path $workFolder 'render.html') -replace '\\', '/')

    # Headless Edge does not take a screenshot of a 32-pixel window, so the favicon is the 512-pixel page drawn at
    # a device scale factor of 1/16.
    $renders = @(
        @{ File = 'large.png'; ScaleFactor = '1' },
        @{ File = 'favicon.png'; ScaleFactor = '0.0625' }
    )
    foreach ($render in $renders) {
        $output = Join-Path $workFolder $render.File
        & $edge --headless=new --disable-gpu --hide-scrollbars --default-background-color=00000000 `
            --window-size=512,512 "--force-device-scale-factor=$($render.ScaleFactor)" "--screenshot=$output" $pageUrl 2>&1 | Out-Null
        # Edge returns before the screenshot is on disk.
        $deadline = (Get-Date).AddSeconds(30)
        while (-not (Test-Path $output)) {
            if ((Get-Date) -gt $deadline) {
                throw "Edge did not write $($render.File)."
            }
            Start-Sleep -Milliseconds 200
        }
    }

    Copy-Item (Join-Path $workFolder 'large.png') (Join-Path $repoRoot 'Varig.png') -Force
    Copy-Item (Join-Path $workFolder 'large.png') (Join-Path $repoRoot 'docs/images/logo.png') -Force
    Copy-Item (Join-Path $workFolder 'favicon.png') (Join-Path $repoRoot 'docs/images/favicon.ico') -Force
    Write-Host 'Rendered Varig.png, docs/images/logo.png and docs/images/favicon.ico.'
}
finally {
    Remove-Item -Recurse -Force $workFolder
}
