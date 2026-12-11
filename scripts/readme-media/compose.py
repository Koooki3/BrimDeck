"""Places the rendered panel images on an invented desktop for the README.

Usage: python compose.py <render folder> <output folder>

The render folder is what ReadmeMedia.exe wrote: transparent captures of the panel and hero/frames.json with the
frames of the animation. Nothing here comes from a real screen: the wallpaper, the window behind the panel and the
pointer are drawn below.
"""

import json
import math
import sys
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

FPS = 30
# The scale the README's pictures are rendered at (ReadmeMedia's ReadmeScale); margins and corners are in DIPs times this.
SCALE = 2


def wallpaper(width, height, seed=0):
    """A soft, muted gradient. Blobs are drawn small, blurred, then enlarged, so the result has no hard edges."""
    small = (max(8, width // 8), max(8, height // 8))
    image = Image.new("RGB", small, (214, 219, 228))
    draw = ImageDraw.Draw(image)
    w, h = small
    blobs = [
        ((-.15, -.4, .55, .9), (178, 192, 212)),
        ((.45, -.3, 1.2, .7), (232, 216, 200)),
        ((.2, .45, .85, 1.5), (198, 192, 216)),
        ((-.2, .6, .35, 1.4), (206, 214, 204)),
    ]
    for (x0, y0, x1, y1), color in blobs:
        draw.ellipse((x0 * w, y0 * h, x1 * w, y1 * h), fill=color)
    image = image.filter(ImageFilter.GaussianBlur(min(w, h) * .28))
    return image.resize((width, height), Image.BICUBIC).convert("RGBA")


def window(size, scale):
    """A light application window with placeholder lines instead of text."""
    width, height = size
    s = scale
    layer = Image.new("RGBA", (width + int(80 * s), height + int(80 * s)), (0, 0, 0, 0))
    shadow = Image.new("RGBA", layer.size, (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((40 * s, 46 * s, 40 * s + width, 46 * s + height), 10 * s, fill=(30, 36, 52, 70))
    layer.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(18 * s)))
    body = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    d = ImageDraw.Draw(body)
    d.rounded_rectangle((0, 0, width - 1, height - 1), 8 * s, fill=(250, 250, 251, 255), outline=(222, 224, 230, 255), width=max(1, round(s)))
    d.rectangle((0, 36 * s, width, 37 * s), fill=(232, 234, 238, 255))
    # Windows 11 title bar: app icon and title at the left, minimize, maximize and close at the right.
    d.rounded_rectangle((14 * s, 11 * s, 28 * s, 25 * s), 3 * s, fill=(96, 132, 196, 255))
    d.rounded_rectangle((38 * s, 15 * s, 128 * s, 21 * s), 3 * s, fill=(214, 218, 225, 255))
    glyph, line = (92, 96, 104, 255), max(1, round(s))
    cy = 18 * s
    for i in range(3):
        cx = width - (23 + (2 - i) * 46) * s
        if i == 0:
            d.line((cx - 5 * s, cy, cx + 5 * s, cy), fill=glyph, width=line)
        elif i == 1:
            d.rectangle((cx - 5 * s, cy - 5 * s, cx + 5 * s, cy + 5 * s), outline=glyph, width=line)
        else:
            d.line((cx - 5 * s, cy - 5 * s, cx + 5 * s, cy + 5 * s), fill=glyph, width=line)
            d.line((cx - 5 * s, cy + 5 * s, cx + 5 * s, cy - 5 * s), fill=glyph, width=line)
    d.rounded_rectangle((0, 37 * s, 190 * s, height - 1), 0, fill=(244, 245, 247, 255))
    for i in range(9):
        y = (58 + i * 22) * s
        d.rounded_rectangle((20 * s, y, (20 + [96, 120, 80, 132, 104, 88, 124, 70, 110][i]) * s, y + 8 * s), 4 * s, fill=(222, 225, 231, 255))
    widths = [260, 420, 360, 500, 300, 460, 390, 220, 480, 340, 410, 280]
    for i, w in enumerate(widths):
        y = (60 + i * 24) * s
        x = (220 + (i % 4 in (1, 2)) * 24) * s
        d.rounded_rectangle((x, y, x + w * s, y + 9 * s), 4.5 * s, fill=(226, 229, 235, 255) if i % 3 else (208, 216, 232, 255))
    layer.alpha_composite(body, (int(40 * s), int(40 * s)))
    return layer, (int(40 * s), int(40 * s))


def cursor(scale, pressed=False):
    """The standard arrow pointer, drawn at four times the size and reduced for smooth edges."""
    points = [(0, 0), (0, 17), (4.2, 13.2), (7, 19.6), (9.4, 18.6), (6.6, 12.3), (12.2, 12.3)]
    factor = 4 * scale * (.88 if pressed else 1)
    size = int(26 * factor)
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(image)
    outline = [(x * factor + 3 * factor, y * factor + 3 * factor) for x, y in points]
    shadow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).polygon([(x + 1.2 * factor, y + 1.8 * factor) for x, y in outline], fill=(0, 0, 0, 90))
    image.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(1.4 * factor)))
    d.polygon(outline, fill=(255, 255, 255, 255), outline=(0, 0, 0, 255), width=max(1, int(1.1 * factor)))
    image = image.resize((size // 4, size // 4), Image.LANCZOS)
    return image, (int(3 * scale), int(3 * scale))


def ease(t):
    t = min(1, max(0, t))
    return t * t * (3 - 2 * t)


def path_at(keys, t):
    """Pointer position at time t; keys are (time, x, y) and moves between them are eased."""
    if t <= keys[0][0]:
        return keys[0][1:]
    for (t0, x0, y0), (t1, x1, y1) in zip(keys, keys[1:]):
        if t <= t1:
            p = ease((t - t0) / (t1 - t0)) if t1 > t0 else 1
            return x0 + (x1 - x0) * p, y0 + (y1 - y0) * p
    return keys[-1][1:]


def rounded(image, radius):
    mask = Image.new("L", image.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, image.width - 1, image.height - 1), radius, fill=255)
    result = image.copy()
    result.putalpha(ImageChops.multiply(result.getchannel("A"), mask))
    return result


def hero(render, out):
    data = json.loads((render / "hero" / "frames.json").read_text(encoding="utf-8"))
    marks, frames = data["marks"], data["frames"]
    scale = marks["scale"]
    stage_w, stage_h = marks["stage"]["width"], marks["stage"]["height"]
    canvas_w, canvas_h = 1000, 340
    ox = (canvas_w - stage_w) / 2
    W, H = round(canvas_w * scale), round(canvas_h * scale)
    background = wallpaper(W, H)
    layer, _ = window((round(820 * scale), round(360 * scale)), scale)
    background.alpha_composite(layer, (round((canvas_w - 820) / 2 * scale) - round(40 * scale), round(96 * scale) - round(40 * scale)))
    arrow, hot = cursor(scale)
    arrow_pressed, hot_pressed = cursor(scale, pressed=True)

    expand, switch, collapse, end = marks["expand"], marks["switch"], marks["collapse"], marks["end"]
    monitor_switch, shelf_switch, devices_switch = marks["monitorSwitch"], marks["shelfSwitch"], marks["devicesSwitch"]
    button, monitor_button = marks["musicButton"], marks["monitorButton"]
    shelf_button, devices_button = marks["shelfButton"], marks["devicesButton"]
    music, monitor, shelf, devices = marks["musicPanel"], marks["monitorPanel"], marks["shelfPanel"], marks["devicesPanel"]
    start = (660, 262)

    def visit(at, target, panel, across, down):
        """The pointer goes to a page's button, presses it at `at`, then rests on the page that opens."""
        rest = (panel["x"] + panel["width"] * across, down)
        return [(at - .35, target["x"] + 2, target["y"] + 2), (at + .35, target["x"] + 2, target["y"] + 2), (at + .95, *rest)], rest

    to_music, on_music = visit(switch, button, music, .56, 168)
    to_monitor, on_monitor = visit(monitor_switch, monitor_button, monitor, .3, 150)
    to_shelf, on_shelf = visit(shelf_switch, shelf_button, shelf, .4, 150)
    to_devices, on_devices = visit(devices_switch, devices_button, devices, .62, devices["height"] - 22)
    later = []
    for name, across, down in (("weather", .3, 150), ("notices", .7, 150), ("agenda", .3, 150)):
        to_page, on_page = visit(marks[name + "Switch"], marks[name + "Button"], marks[name + "Panel"], across, down)
        later.append((marks[name + "Switch"], to_page, on_page))
    keys = [
        (0.0, *start),
        (expand - .15, stage_w / 2 + 4, 17),
        (expand + .15, stage_w / 2 + 4, 20),
        (expand + .9, 250, 150),
        *to_music,
        (monitor_switch - .9, *on_music),
        *to_monitor,
        (shelf_switch - .9, *on_monitor),
        *to_shelf,
        (devices_switch - .9, *on_shelf),
        *to_devices,
    ]
    resting = on_devices
    for at, to_page, on_page in later:
        keys += [(at - .9, *resting), *to_page]
        resting = on_page
    last = marks["agendaPanel"]
    keys += [
        (collapse - .6, *resting),
        (collapse, last["x"] + last["width"] * .6, last["height"] + 34),
        (end, *start),
    ]
    times = [f["time"] for f in frames]
    images = {}

    def frame_at(t):
        i = min(range(len(times)), key=lambda k: abs(times[k] - t))
        if i not in images:
            images[i] = Image.open(render / "hero" / frames[i]["file"]).convert("RGBA")
        return images[i]

    output = []
    for n in range(int(end * FPS)):
        t = n / FPS
        canvas = background.copy()
        canvas.alpha_composite(frame_at(t), (round(ox * scale), 0))
        x, y = path_at(keys, t)
        pressed = any(s - .08 <= t <= s + .06 for s in (switch, monitor_switch, shelf_switch, devices_switch, *(at for at, _, _ in later)))
        sprite, spot = (arrow_pressed, hot_pressed) if pressed else (arrow, hot)
        canvas.alpha_composite(sprite, (round((ox + x) * scale) - spot[0], round(y * scale) - spot[1]))
        output.append(rounded(canvas, round(12 * scale)))
    duration = round(1000 / FPS)
    # Lossless WebP: the same pixels as an animated PNG at about half the size (checked 2026-12-06: 16.9 MB against 33 MB).
    output[0].save(out / "hero.webp", save_all=True, append_images=output[1:], duration=duration, loop=0, lossless=True, method=4)
    return len(output)


def still(render, out, name, margin=(48, 0, 48, 48), scale=SCALE, radius=12):
    """A capture on the wallpaper; margin is left, top, right, bottom in DIPs around the visible panel."""
    image = Image.open(render / f"{name}.png").convert("RGBA")
    x0, y0, x1, y1 = image.getbbox()
    left, top, right, bottom = (round(m * scale) for m in margin)
    box = (x0 - left, 0, x1 + right, y1 + bottom)
    canvas = wallpaper(box[2] - box[0], box[3] - box[1])
    canvas.alpha_composite(image, (-box[0], -box[1]))
    rounded(canvas, round(radius * scale)).save(out / f"{name}.png", optimize=True)


def clock_grid(render, out, name="compact-clock", columns=2, scale=SCALE, margin=(36, 0, 36, 30), radius=10, gap=10, listing="clocks.json"):
    """Clock samples in a grid. Each cell is framed exactly like compact-notch.png, so at the same README scale
    (width x 0.225) its notch shows at the same size; a small label sits in the bottom padding. The panel themes use the
    same grid with their own listing."""
    data = json.loads((render / listing).read_text(encoding="utf-8"))
    font = None
    for face in (r"C:\Windows\Fonts\msyh.ttc", r"C:\Windows\Fonts\segoeui.ttf"):
        try:
            font = ImageFont.truetype(face, round(10.5 * scale))
            break
        except OSError:
            pass
    font = font or ImageFont.load_default()
    cells = []
    for item in data:
        image = Image.open(render / item["file"]).convert("RGBA")
        x0, y0, x1, y1 = image.getbbox()
        left, top, right, bottom = (round(m * scale) for m in margin)
        box = (x0 - left, 0, x1 + right, y1 + bottom)
        cell = wallpaper(box[2] - box[0], box[3] - box[1])
        cell.alpha_composite(image, (-box[0], -box[1]))
        draw = ImageDraw.Draw(cell)
        draw.text((cell.width / 2, cell.height - bottom / 2), item["title"], font=font, fill=(64, 68, 82, 255), anchor="mm")
        cells.append(rounded(cell, round(radius * scale)))
    w, h = max(c.width for c in cells), max(c.height for c in cells)
    g = round(gap * scale)
    rows = (len(cells) + columns - 1) // columns
    sheet = Image.new("RGBA", (columns * w + (columns - 1) * g, rows * h + (rows - 1) * g), (0, 0, 0, 0))
    for i, cell in enumerate(cells):
        sheet.alpha_composite(cell, ((i % columns) * (w + g) + (w - cell.width) // 2, (i // columns) * (h + g)))
    sheet.save(out / f"{name}.png", optimize=True)


def window_shot(render, out, name, scale=1.5, margin=40, radius=8):
    """A captured window with Windows 11 corners and shadow, on the wallpaper."""
    image = rounded(Image.open(render / f"{name}.png").convert("RGBA"), round(radius * scale))
    m = round(margin * scale)
    canvas = wallpaper(image.width + 2 * m, image.height + 2 * m)
    shadow = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((m, m + 8 * scale, m + image.width, m + image.height + 8 * scale), radius * scale, fill=(20, 24, 36, 110))
    canvas.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(16 * scale)))
    canvas.alpha_composite(image, (m, m))
    rounded(canvas, round(12 * scale)).save(out / f"{name}.png", optimize=True)


# The capsule's middle from the screen's left edge in DIPs (ReadmeMedia's TaskbarSpot).
TASKBAR_SPOT = 240


def taskbar_still(render, out, name="compact-taskbar", width=1600, above=56, bar=48, scale=SCALE):
    """The capsule in a Windows 11 taskbar (light theme): the bottom of a desktop, the taskbar with its buttons centred, the tray
    and the clock at the right, and the capsule at the left end between the screen's edge and the Start button. Every icon is
    centred on the taskbar's middle line (24 DIP down); only the focused app has a highlight and the long blue indicator, the
    other running apps a short grey one. Drawn at twice the scale and reduced, so the shapes have smooth edges."""
    ss = 2
    f = scale * ss
    english = render.name.lower().startswith("en")
    W, H = round(width * f), round((above + bar) * f)
    top = above * f
    CY = 24
    canvas = wallpaper(W, H)
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    assets = Path(__file__).resolve().parent / "taskbar-icons"

    def P(x, y):
        return (x * f, top + y * f)

    def R(x, y, w, h):
        return (x * f, top + y * f, (x + w) * f, top + (y + h) * f)

    def rr(x, y, w, h, r, fill=None, outline=None, stroke=0):
        d.rounded_rectangle(R(x, y, w, h), r * f, fill=fill, outline=outline, width=round(stroke * f) if stroke else 0)

    def line(points, fill, width):
        d.line([P(x, y) for x, y in points], fill=fill, width=round(width * f), joint="curve")

    def font(size, face):
        return ImageFont.truetype(face, round(size * f))

    # Light acrylic over the wallpaper and a hairline on top.
    for x in range(0, W, 4):
        t = x / W
        u = min(1, t / .45) if t <= .45 else (t - .45) / .55
        c = (184 + 21 * u, 203 + 16 * u, 236 + 6 * u) if t <= .45 else (205 - 9 * u, 219 - 7 * u, 242 - 2 * u)
        d.rectangle((x, top, x + 4, H), fill=(round(c[0]), round(c[1]), round(c[2]), 232))
    d.rectangle((0, top, W, top + f), fill=(255, 255, 255, 150))

    # The buttons: 40 DIP squares 4 DIP apart, 4 DIP from the top, so their middles are on the middle line; icons 24 DIP.
    ink = (32, 34, 40, 255)
    white = (255, 255, 255, 255)
    accent = (0, 103, 192, 255)
    buttons = ["start", "search", "folder", "edge", "chrome", "terminal", "music"]
    state = {"terminal": "focused", "folder": "running", "edge": "running", "chrome": "running"}
    widths = {"search": 210}
    total = sum(widths.get(b, 40) for b in buttons) + 4 * (len(buttons) - 1)
    x = width / 2 - total / 2

    def paste(name, x0, y0, size):
        icon = Image.open(assets / f"{name}.png").convert("RGBA")
        icon = icon.crop(icon.getbbox()).resize((round(size * f), round(size * f)), Image.LANCZOS)
        layer.alpha_composite(icon, (round(x0 * f), round(top + y0 * f)))

    for b in buttons:
        w = widths.get(b, 40)
        if b == "search":
            rr(x, CY - 16, w, 32, 16, fill=(255, 255, 255, 205), outline=(0, 0, 0, 18), stroke=1)
            d.ellipse(R(x + 14, CY - 6, 10, 10), outline=ink, width=round(1.5 * f))
            line([(x + 22.2, CY + 2.2), (x + 26, CY + 6)], ink, 1.5)
            d.text(P(x + 36, CY), "Search" if english else "搜索", font=font(14, r"C:\Windows\Fonts\msyh.ttc"), fill=(96, 99, 110, 255), anchor="lm")
            x += w + 4
            continue
        s = state.get(b)
        if s == "focused":
            rr(x, CY - 20, 40, 40, 4, fill=(255, 255, 255, 170), outline=(0, 0, 0, 14), stroke=1)
            rr(x + 12, CY + 17, 16, 3, 1.5, fill=accent)
        elif s == "running":
            rr(x + 17, CY + 17, 6, 3, 1.5, fill=(122, 126, 136, 255))
        ix, iy = x + 8, CY - 12
        if b == "start":
            for i, j in ((0, 0), (1, 0), (0, 1), (1, 1)):
                rr(ix + 1.5 + i * 11, iy + 1.5 + j * 11, 10, 10, 1, fill=(0, 120, 212, 255))
        elif b == "folder":
            rr(ix + 1, iy + 3, 22, 18, 2, fill=(232, 168, 32, 255))
            rr(ix + 1, iy + 7, 22, 14, 2, fill=(255, 204, 72, 255))
        elif b == "terminal":
            rr(ix + 1, iy + 3, 22, 18, 3.5, fill=(43, 47, 58, 255))
            line([(ix + 6, iy + 9), (ix + 9.5, iy + 12), (ix + 6, iy + 15)], (232, 234, 240, 255), 1.8)
            line([(ix + 11.5, iy + 15.5), (ix + 18, iy + 15.5)], (232, 234, 240, 255), 1.8)
        elif b in ("edge", "chrome"):
            paste(b, ix, iy, 24)
        elif b == "music":
            d.ellipse(R(ix + 1, iy + 1, 22, 22), fill=(229, 72, 77, 255))
            line([(ix + 10, iy + 16.5), (ix + 10, iy + 7.5), (ix + 16.5, iy + 6), (ix + 16.5, iy + 14.5)], white, 1.7)
            d.ellipse(R(ix + 6.6, iy + 14.6, 3.8, 3.8), fill=white)
            d.ellipse(R(ix + 13.1, iy + 12.7, 3.8, 3.8), fill=white)
        x += w + 4

    # The tray at the right, each icon centred on the middle line: the hidden icons' arrow, network, volume, battery; then the
    # clock (time over date, both centred on one another) and the notifications bell.
    bell_x = width - 12 - 16
    clock_mid = bell_x - 12 - 34
    tray_right = clock_mid - 34 - 14
    face = r"C:\Windows\Fonts\segoeui.ttf"
    # The clock as Windows writes it for the language (en-US: 12-hour time, month/day/year).
    d.text(P(clock_mid, CY - 8), "2:20 PM" if english else "14:20", font=font(12, face), fill=(27, 28, 33, 255), anchor="mm")
    d.text(P(clock_mid, CY + 9), "11/22/2026" if english else "2026/11/22", font=font(12, face), fill=(27, 28, 33, 255), anchor="mm")
    # Bell, 16 DIP box centred on the line.
    bx, by = bell_x, CY - 8
    d.arc(R(bx + 2.5, by + 1, 11, 11), 180, 360, fill=ink, width=round(1.3 * f))
    line([(bx + 2.5, by + 6.5), (bx + 2.5, by + 11), (bx + 1, by + 12.8), (bx + 15, by + 12.8), (bx + 13.5, by + 11), (bx + 13.5, by + 6.5)], ink, 1.3)
    d.arc(R(bx + 6, by + 12.2, 4, 3.6), 0, 180, fill=ink, width=round(1.3 * f))
    # Battery: 20 x 10 DIP body and its tip, centred.
    tx = tray_right - 22
    rr(tx, CY - 5, 19, 10, 2.5, outline=ink, stroke=1.3)
    rr(tx + 2.2, CY - 2.8, 11, 5.6, 1, fill=ink)
    rr(tx + 19.8, CY - 2, 1.8, 4, .9, fill=ink)
    # Volume: speaker and two waves, centred.
    vx = tx - 30
    d.polygon([P(vx, CY - 3.5), P(vx + 3.5, CY - 3.5), P(vx + 8, CY - 7.5), P(vx + 8, CY + 7.5), P(vx + 3.5, CY + 3.5), P(vx, CY + 3.5)], outline=ink, width=round(1.3 * f))
    d.arc(R(vx + 6, CY - 4.5, 8, 9), -60, 60, fill=ink, width=round(1.3 * f))
    d.arc(R(vx + 6, CY - 8, 13, 16), -60, 60, fill=ink, width=round(1.3 * f))
    # Network: three arcs and a dot, the whole centred on the line.
    wx = vx - 26
    base = CY + 6
    for r in (11, 7.5, 4):
        d.arc(R(wx + 8 - r, base - r, 2 * r, 2 * r), 225, 315, fill=ink, width=round(1.4 * f))
    d.ellipse(R(wx + 7, base - 1, 2, 2), fill=ink)
    # The arrow of the hidden icons.
    ax = wx - 24
    line([(ax, CY + 2), (ax + 4, CY - 2), (ax + 8, CY + 2)], ink, 1.3)

    canvas.alpha_composite(layer)
    canvas = canvas.resize((W // ss, H // ss), Image.LANCZOS)

    # The capsule as BrimDeck drew it, its middle at TASKBAR_SPOT and on the taskbar's middle line.
    image = Image.open(render / f"{name}.png").convert("RGBA")
    capsule = image.crop(image.getbbox())
    canvas.alpha_composite(capsule, (round(TASKBAR_SPOT * scale - capsule.width / 2), round((above + CY) * scale - capsule.height / 2)))
    rounded(canvas, round(12 * scale)).save(out / f"{name}.png", optimize=True)

def main():
    render, out = Path(sys.argv[1]), Path(sys.argv[2])
    out.mkdir(parents=True, exist_ok=True)
    for name in ["usage", "details", "music", "monitor", "devices", "clipboard", "weather", "notices", "planner"]:
        if (render / f"{name}.png").exists():
            still(render, out, name)
    for name in ["compact-notch", "compact-notch-lyrics", "compact-capsule", "compact-line", "compact-alert", "compact-monitor", "compact-devices", "compact-notices", "compact-agenda", "compact-weather"]:
        if (render / f"{name}.png").exists():
            still(render, out, name, margin=(36, 0, 36, 30), radius=10)
    if (render / "compact-taskbar.png").exists():
        taskbar_still(render, out)
    if (render / "clocks.json").exists():
        clock_grid(render, out)
    if (render / "themes.json").exists():
        clock_grid(render, out, "themes", margin=(24, 0, 24, 30), listing="themes.json")
    if (render / "settings.png").exists():
        window_shot(render, out, "settings")
    icon = Image.open(Path(__file__).resolve().parents[2] / "src" / "BrimDeck" / "Assets" / "BrimDeck.ico")
    icon.size = max(icon.info["sizes"])
    icon.convert("RGBA").resize((128, 128), Image.LANCZOS).save(out.parents[1] / "icon.png", optimize=True)
    print("hero frames:", hero(render, out))


if __name__ == "__main__":
    main()
