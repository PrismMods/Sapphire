#!/bin/bash
# Export the icon art (Sapphire/Resources/Icons/*.svg: 24x24 artboard, white on transparent) to
# the 48px PNGs the csproj embeds. Edit the SVGs in any vector tool, keep the 24x24 viewBox,
# then rerun. Needs rsvg-convert (brew install librsvg).
set -e
cd "$(dirname "$0")/../Sapphire/Resources/Icons"
for f in *.svg; do rsvg-convert -w 48 -h 48 "$f" -o "${f%.svg}.png"; done
echo "$(ls *.svg | wc -l | tr -d ' ') icons exported"
