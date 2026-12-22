#!/usr/bin/env python3
"""Generate multi-resolution Yoink.ico matching the macOS AppIcon design."""

import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def render_icon(size: int) -> Image.Image:
    # Supersample 4x for crisp antialiasing even at 16px/32px.
    scale = 4
    s = size * scale
    canvas = Image.new("RGBA", (s, s), (0, 0, 0, 0))

    inset = s * 0.098
    left = inset
    top = inset
    right = s - inset
    bottom = s - inset
    rect_w = right - left
    corner_r = rect_w * 0.2237

    # Soft ambient drop shadow
    shadow_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shadow_draw = ImageDraw.Draw(shadow_layer)
    shadow_offset_y = s * 0.015
    shadow_draw.rounded_rectangle(
        [left, top + shadow_offset_y, right, bottom + shadow_offset_y],
        radius=corner_r,
        fill=(0, 0, 0, int(255 * 0.24)),
    )
    shadow_layer = shadow_layer.filter(ImageFilter.GaussianBlur(radius=s * 0.032))
    canvas.alpha_composite(shadow_layer)

    # Rounded-rect mask
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([left, top, right, bottom], radius=corner_r, fill=255)

    # Diagonal blue -> indigo gradient matching generate_icon.swift:
    # (0.04, 0.52, 1.0) top-left -> (0.28, 0.27, 0.92) bottom-right
    grad = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    px = grad.load()
    span = rect_w * 2.0
    for y in range(int(top), min(s, int(bottom) + 1)):
        for x in range(int(left), min(s, int(right) + 1)):
            t = ((x - left) + (y - top)) / span
            t = max(0.0, min(1.0, t))
            r = int(round(lerp(0.04, 0.28, t) * 255))
            g = int(round(lerp(0.52, 0.27, t) * 255))
            b = int(round(lerp(1.00, 0.92, t) * 255))
            # Subtle top gloss highlight fading to midY
            gloss_t = 1.0 - max(0.0, min(1.0, (y - top) / (rect_w * 0.5)))
            gloss_a = 0.26 * gloss_t
            r = int(round(r * (1 - gloss_a) + 255 * gloss_a))
            g = int(round(g * (1 - gloss_a) + 255 * gloss_a))
            b = int(round(b * (1 - gloss_a) + 255 * gloss_a))
            px[x, y] = (r, g, b, 255)

    clipped = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    clipped.paste(grad, (0, 0), mask)
    canvas.alpha_composite(clipped)

    # Inner white crisp border highlight
    border_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    border_w = max(2, int(round(s * 0.008)))
    ImageDraw.Draw(border_layer).rounded_rectangle(
        [left, top, right, bottom],
        radius=corner_r,
        outline=(255, 255, 255, int(255 * 0.24)),
        width=border_w,
    )
    canvas.alpha_composite(border_layer)

    # Download arrow + tray glyph (Note: PIL Y is top-down vs CoreGraphics bottom-up)
    cx = s * 0.5
    line_w = max(2, int(round(s * 0.072)))
    cap_r = line_w / 2.0

    def draw_glyph(target: Image.Image, color: tuple[int, int, int, int], dy: float = 0.0) -> None:
        d = ImageDraw.Draw(target)
        # Convert CoreGraphics bottom-up Y fractions to PIL top-down Y fractions
        shaft_top = s * (1.0 - 0.695) + dy
        shaft_bot = s * (1.0 - 0.375) + dy
        head_y = s * (1.0 - 0.505) + dy
        tip_y = s * (1.0 - 0.355) + dy
        tray_y = s * (1.0 - 0.265) + dy
        head_dx = s * 0.145
        tray_dx = s * 0.20

        def round_line(p1, p2):
            d.line([p1, p2], fill=color, width=line_w, joint="curve")
            for x, y in (p1, p2):
                d.ellipse([x - cap_r, y - cap_r, x + cap_r, y + cap_r], fill=color)

        round_line((cx, shaft_top), (cx, shaft_bot))
        round_line((cx - head_dx, head_y), (cx, tip_y))
        round_line((cx, tip_y), (cx + head_dx, head_y))
        round_line((cx - tray_dx, tray_y), (cx + tray_dx, tray_y))

    glyph_shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    draw_glyph(glyph_shadow, (0, 0, 0, int(255 * 0.22)), dy=s * 0.012)
    glyph_shadow = glyph_shadow.filter(ImageFilter.GaussianBlur(radius=s * 0.025))
    canvas.alpha_composite(glyph_shadow)

    glyph = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    draw_glyph(glyph, (255, 255, 255, int(255 * 0.97)))
    canvas.alpha_composite(glyph)

    return canvas.resize((size, size), Image.Resampling.LANCZOS)


def main() -> None:
    if len(sys.argv) < 2:
        print("Usage: generate_icon.py <output.ico>", file=sys.stderr)
        sys.exit(1)

    output = Path(sys.argv[1])
    output.parent.mkdir(parents=True, exist_ok=True)

    # Render highest resolution master and save multi-size ICO
    sizes = [16, 24, 32, 48, 64, 128, 256]
    master = render_icon(256)
    master.save(output, format="ICO", sizes=[(n, n) for n in sizes])
    print(f"Generated {output} ({output.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
