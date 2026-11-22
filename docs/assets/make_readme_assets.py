"""Export separate README brand mark + Workspace screenshot (no composite hero).

Workspace source is a scrubbed Latch.UI browser-showcase capture (FALLBACK_STATE
with showcase SVG icons). Re-capture like latch-rules.png (Edge headless, not
Cursor IDE browser CDP — that surface tiles at ~1662x1080):

  pnpm --dir src/Latch.UI exec vite preview --port 4173 --host 127.0.0.1 --strictPort
  msedge --headless=new --disable-gpu --hide-scrollbars \\
    --force-device-scale-factor=2 --window-size=1300,780 --virtual-time-budget=8000 \\
    --screenshot=docs/assets/latch-workspace-source.png \\
    \"http://127.0.0.1:4173/?tab=workspace&sysDark=1&accent=0078D4\"

Use height 780 (not 500): MonitorStudio bezel scales with viewportHeight
(~0.28×), so short windows crush the stage and make the monitor top look clipped.
export_workspace() trims empty layouts padding below the cards after capture.
"""

from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

REPO = Path(__file__).resolve().parents[2]
ASSETS = REPO / "docs" / "assets"
SRC_SHOT = ASSETS / "latch-workspace-source.png"
ICO_PATH = REPO / "src" / "Latch.App" / "Assets" / "Latch.ico"
OUT_MARK = ASSETS / "latch-mark.png"
OUT_WORKSPACE = ASSETS / "latch-workspace.png"

# Stock dark primary used by LatchBrandIcon / Latch.ico
PRIMARY = (76, 194, 255, 255)
GREY_TOP = (181, 181, 182, 255)
GREY_BOTTOM = (108, 108, 109, 255)
TILE = (35, 35, 35, 255)
BORDER = (54, 54, 54, 255)

# CSS-px padding kept under the last active UI row after trimming empty stage well.
WORKSPACE_BOTTOM_PAD_CSS = 40
WORKSPACE_FRAME_PAD = 56


def render_mark(size: int = 256) -> Image.Image:
    """Match LatchBrandIcon geometry (24px grid scaled)."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    scale = size / 24.0
    border = scale
    pad = 4.0 * scale
    gap = 2.0 * scale
    outer_r = 5.0 * scale
    pane_r = 1.5 * scale

    d.rounded_rectangle(
        [0.5, 0.5, size - 1.5, size - 1.5],
        radius=outer_r,
        fill=BORDER,
    )
    d.rounded_rectangle(
        [border, border, size - border, size - border],
        radius=max(0.0, outer_r - border),
        fill=TILE,
    )

    content = size - (2.0 * (border + pad))
    x = border + pad
    y = border + pad
    left_w = (content - gap) * (1.2 / 2.2)
    right_w = (content - gap) - left_w
    row_h = (content - gap) / 2.0
    right_x = x + left_w + gap

    d.rounded_rectangle([x, y, x + left_w, y + content], radius=pane_r, fill=PRIMARY)
    d.rounded_rectangle(
        [right_x, y, right_x + right_w, y + row_h],
        radius=pane_r,
        fill=GREY_TOP,
    )
    d.rounded_rectangle(
        [right_x, y + row_h + gap, right_x + right_w, y + content],
        radius=pane_r,
        fill=GREY_BOTTOM,
    )
    return img


def largest_ico_frame(path: Path) -> Image.Image | None:
    try:
        ico = Image.open(path)
    except OSError:
        return None
    frames: list[Image.Image] = []
    i = 0
    while True:
        try:
            ico.seek(i)
        except EOFError:
            break
        frames.append(ico.copy().convert("RGBA"))
        i += 1
    if not frames:
        return None
    frames.sort(key=lambda im: im.size[0] * im.size[1], reverse=True)
    return frames[0]


def export_mark() -> None:
    ico = largest_ico_frame(ICO_PATH)
    if ico is not None and ico.size[0] >= 128:
        mark = ico.resize((256, 256), Image.Resampling.LANCZOS)
    else:
        mark = render_mark(256)
    mark.save(OUT_MARK, "PNG", optimize=True)
    print(f"saved {OUT_MARK} {mark.size}")


def trim_workspace_source(shot: Image.Image) -> Image.Image:
    """Drop empty layouts padding while keeping the tall-viewport stage bezel."""
    rgb = shot.convert("RGB")
    pixels = rgb.load()
    width, height = rgb.size
    # Infer device scale from capture width (Edge uses 1300 CSS @ 2× → 2600).
    dpr = max(1, round(width / 1300)) if width >= 1200 else 2
    step = max(4, dpr * 2)

    def row_is_active(y: int) -> bool:
        activity = 0
        samples = 0
        for x in range(0, width, step):
            r, g, b = pixels[x, y]
            samples += 1
            # Flat app chrome bg is ~29–35; UI chrome/text lifts mean+std.
            if r + g + b > 90 or abs(r - g) + abs(g - b) > 18:
                activity += 1
        return activity > max(3, samples // 40)

    last = 0
    for y in range(height - 1, -1, -1):
        if row_is_active(y):
            last = y
            break
    if last <= 0:
        return shot

    bottom = min(height, last + 1 + WORKSPACE_BOTTOM_PAD_CSS * dpr)
    if bottom >= height - dpr:
        return shot
    return shot.crop((0, 0, width, bottom))


def export_workspace() -> None:
    if not SRC_SHOT.is_file():
        raise FileNotFoundError(
            f"Missing scrubbed Workspace source: {SRC_SHOT}\n"
            "Capture Latch.UI showcase (?tab=workspace&sysDark=1&accent=0078D4) first."
        )

    original = Image.open(SRC_SHOT).convert("RGBA")
    original_size = original.size
    shot = trim_workspace_source(original)
    # Persist trimmed source so README inputs stay content-tight.
    if shot.size != original_size:
        shot.convert("RGB").save(SRC_SHOT, "PNG", optimize=True)
        print(f"trimmed {SRC_SHOT} {shot.size}")

    target_w = 1800
    scale = target_w / shot.width
    shot = shot.resize(
        (target_w, int(shot.height * scale)),
        Image.Resampling.LANCZOS,
    )

    pad = WORKSPACE_FRAME_PAD
    canvas_w = shot.width + (2 * pad)
    canvas_h = shot.height + (2 * pad)
    base = Image.new("RGBA", (canvas_w, canvas_h), (14, 14, 16, 255))

    shadow = Image.new("RGBA", (shot.width + 48, shot.height + 48), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        [20, 24, shot.width + 20, shot.height + 28],
        radius=18,
        fill=(0, 0, 0, 100),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(18))
    base.alpha_composite(shadow, (pad - 20, pad - 20))

    mask = Image.new("L", shot.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        [0, 0, shot.width - 1, shot.height - 1],
        radius=14,
        fill=255,
    )
    rounded = Image.new("RGBA", shot.size, (0, 0, 0, 0))
    rounded.paste(shot, (0, 0), mask)
    base.alpha_composite(rounded, (pad, pad))

    # PIL writes outline RGBA without blending; composite so RGB export isn't pure white.
    stroke = Image.new("RGBA", base.size, (0, 0, 0, 0))
    ImageDraw.Draw(stroke).rounded_rectangle(
        [pad, pad, pad + shot.width - 1, pad + shot.height - 1],
        radius=14,
        outline=(255, 255, 255, 28),
        width=1,
    )
    base.alpha_composite(stroke)

    final = base.convert("RGB")
    final.save(OUT_WORKSPACE, "PNG", optimize=True)
    print(f"saved {OUT_WORKSPACE} {final.size}")


def main() -> None:
    export_mark()
    export_workspace()


if __name__ == "__main__":
    main()
