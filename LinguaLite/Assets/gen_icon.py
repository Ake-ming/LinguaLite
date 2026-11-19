# -*- coding: utf-8 -*-
"""
LinguaLite 应用图标生成器。

品牌：绿色圆角方块 + 白色「译」字（与 Ui/Widgets.cs 的 Layout.BrandMark 一致）。

每个尺寸都**单独渲染**：
  背景   —— 在 4~8 倍画布上画圆角矩形/渐变/内高光，再 LANCZOS 缩到目标尺寸；
  字形   —— 在超高分辨率下排版、取字形墨迹包围盒，再按目标墨迹高度精确缩放到
            *最终像素尺寸*，最后以整数坐标贴到背景上，保证小尺寸笔画不糊。

产物：
  app.ico            多尺寸 PNG 帧（16/20/24/32/40/48/64/128/256），ICO 容器手工拼装
  app.png            256x256 单图
  icon-preview.png   白底 / 深灰底两行实际像素预览 + 8 倍放大校验条
"""
import io
import os
import struct

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))

# ----------------------------------------------------------------------------
# 品牌色
# ----------------------------------------------------------------------------
GREEN_LIGHT = (0x16, 0xC1, 0x72)   # #16C172 渐变起点（左上）
GREEN_DARK = (0x0B, 0x9A, 0x56)    # #0B9A56 渐变终点（右下）
GREEN_SOLID = (0x12, 0xB7, 0x6A)   # #12B76A 小尺寸纯色底（= Theme.Accent）
DARK_BG = (0x1F, 0x23, 0x29)       # #1F2329 预览深色底

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

FONT_CANDIDATES = [
    (r"C:\Windows\Fonts\msyhbd.ttc", 0),
    (r"C:\Windows\Fonts\msyh.ttc", 0),
    (r"C:\Windows\Fonts\msyh.ttc", 1),
    (r"C:\Windows\Fonts\simhei.ttf", 0),
    ("DejaVuSans-Bold.ttf", 0),
]

GLYPH = "译"


def _hex(c):
    return "#%02X%02X%02X" % c


# ----------------------------------------------------------------------------
# 字体
# ----------------------------------------------------------------------------
def pick_font():
    for path, index in FONT_CANDIDATES:
        try:
            probe = ImageFont.truetype(path, 64, index=index)
            if probe.getmask(GLYPH).getbbox() is None:
                continue
            return path, index
        except Exception:
            continue
    raise RuntimeError("找不到可用的中文字体")


FONT_PATH, FONT_INDEX = pick_font()


def font_at(px):
    return ImageFont.truetype(FONT_PATH, px, index=FONT_INDEX)


# ----------------------------------------------------------------------------
# 背景
# ----------------------------------------------------------------------------
def _diag_gradient(w, h, c1=GREEN_LIGHT, c2=GREEN_DARK):
    """左上 -> 右下的对角线性渐变（float32 RGB 数组）。"""
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    t = (xs / max(w - 1, 1) + ys / max(h - 1, 1)) / 2.0
    t = t[..., None]
    a = np.array(c1, dtype=np.float32)
    b = np.array(c2, dtype=np.float32)
    return a * (1.0 - t) + b * t


def _rounded_mask(w, h, radius):
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, w - 1, h - 1], radius=radius, fill=255)
    return mask


def _resize_rgba(img, size):
    """
    alpha 正确的缩小：先预乘 alpha，双线性/LANCZOS 缩小后再还原，
    这样圆角边缘不会出现半透明的暗色描边（Pillow 直接 resize RGBA 会有）。
    """
    arr = np.asarray(img, dtype=np.float32) / 255.0
    alpha = arr[..., 3:4]
    pre = np.concatenate([arr[..., :3] * alpha, alpha], axis=2)
    pre_img = Image.fromarray((pre * 255.0 + 0.5).astype(np.uint8), "RGBA")
    pre_img = pre_img.resize(size, Image.LANCZOS)
    out = np.asarray(pre_img, dtype=np.float32) / 255.0
    a = np.clip(out[..., 3:4], 1e-6, 1.0)
    rgb = np.clip(out[..., :3] / a, 0.0, 1.0)
    res = np.concatenate([rgb, out[..., 3:4]], axis=2)
    return Image.fromarray((res * 255.0 + 0.5).astype(np.uint8), "RGBA")


def build_background(size, style, ss, hi_s=0.11, lo_s=0.13):
    """style: rich（渐变+柔光）| weak（极弱渐变）| flat（纯色）。"""
    W = size * ss
    radius = 0.22 * W

    if style == "flat":
        rgb = np.empty((W, W, 3), dtype=np.float32)
        rgb[..., 0], rgb[..., 1], rgb[..., 2] = GREEN_SOLID
    elif style == "weak":
        solid = np.array(GREEN_SOLID, dtype=np.float32)
        rgb = solid[None, None, :] * 0.72 + _diag_gradient(W, W) * 0.28
    else:  # rich
        rgb = _diag_gradient(W, W)
        ys = (np.arange(W, dtype=np.float32) / max(W - 1, 1))[:, None]
        # 顶部柔和内高光（暗示受光面，保持扁平现代）
        hi = (np.clip(1.0 - ys / 0.62, 0.0, 1.0) ** 2.2) * hi_s
        rgb = rgb * (1.0 - hi[..., None]) + 255.0 * hi[..., None]
        # 底部极弱压暗，给方块一点体积感
        lo = (np.clip((ys - 0.52) / 0.48, 0.0, 1.0) ** 2.0) * lo_s
        rgb = rgb * (1.0 - lo[..., None]) + 12.0 * lo[..., None]

    rgb8 = np.clip(rgb, 0, 255).astype(np.uint8)
    base = Image.fromarray(rgb8, "RGB").convert("RGBA")
    base.putalpha(_rounded_mask(W, W, radius))
    # 全画布 RGB 都有效，缩小后边缘不会出现暗边
    return _resize_rgba(base, (size, size))


# ----------------------------------------------------------------------------
# 字形
# ----------------------------------------------------------------------------
def glyph_smooth(target_h, weight=0.0):
    """大尺寸用：超高分辨率排版后按墨迹高度缩到目标像素（平滑、细腻）。"""
    F = 400
    font = font_at(F)
    stroke = int(round(F * weight))
    canvas = Image.new("L", (F * 3, F * 3), 0)
    ImageDraw.Draw(canvas).text(
        (F, F), GLYPH, font=font, fill=255,
        stroke_width=stroke, stroke_fill=255,
    )
    ink = canvas.crop(canvas.getbbox())
    ratio = target_h / float(ink.height)
    w = max(1, int(round(ink.width * ratio)))
    return ink.resize((w, target_h), Image.LANCZOS)


def glyph_direct(size, ink_frac, weight=0.0):
    """
    小尺寸用：直接以目标像素字号排版，交给 FreeType 自己做栅格化，
    笔画落在整像素上，比「大图缩小」清楚得多（这里同时充当笔画微调）。
    """
    target = size * ink_frac
    lo, hi = 4.0, size * 4.0
    best = None
    for _ in range(30):
        mid = (lo + hi) / 2.0
        f = ImageFont.truetype(FONT_PATH, max(4, int(round(mid))), index=FONT_INDEX)
        stroke = int(round(mid * weight))
        box = f.getbbox(GLYPH, stroke_width=stroke)
        h = box[3] - box[1]
        best = (f, stroke)
        if abs(h - target) <= 0.5:
            break
        if h < target:
            lo = mid
        else:
            hi = mid
    f, stroke = best
    pad = size
    canvas = Image.new("L", (size * 2 + pad * 2, size * 2 + pad * 2), 0)
    ImageDraw.Draw(canvas).text(
        (pad, pad), GLYPH, font=f, fill=255,
        stroke_width=stroke, stroke_fill=255,
    )
    return canvas.crop(canvas.getbbox())


def sharpen_alpha(alpha, squash):
    """把 alpha 曲线拉陡：小尺寸的 1px 笔画更实，笔画之间的缝隙更干净。"""
    if squash <= 0:
        return alpha
    arr = np.asarray(alpha, dtype=np.float32) / 255.0
    arr = np.clip((arr - squash) / (1.0 - 2.0 * squash), 0.0, 1.0)
    return Image.fromarray((arr * 255).astype(np.uint8), "L")


# 每个尺寸独立的参数：风格 / 字形墨迹高度占边长比例 / 笔画加粗 / alpha 拉陡量
SPEC = {
    16:  dict(style="flat", ink=0.760, weight=0.000, squash=0.16, ss=8),
    20:  dict(style="flat", ink=0.748, weight=0.000, squash=0.13, ss=8),
    24:  dict(style="flat", ink=0.730, weight=0.000, squash=0.10, ss=8),
    32:  dict(style="weak", ink=0.705, weight=0.000, squash=0.06, ss=8),
    40:  dict(style="weak", ink=0.680, weight=0.000, squash=0.03, ss=6),
    48:  dict(style="rich", ink=0.655, weight=0.000, squash=0.00, ss=5),
    64:  dict(style="rich", ink=0.635, weight=0.000, squash=0.00, ss=4),
    128: dict(style="rich", ink=0.615, weight=0.000, squash=0.00, ss=4),
    256: dict(style="rich", ink=0.600, weight=0.000, squash=0.00, ss=4),
}


def _clean_transparent_rgb(img):
    """把几乎全透明的像素（8bit 预乘量化后 RGB 会变成 0）填成品牌绿，
    避免任何渲染器/缩放器在透明区采到黑色产生暗边。"""
    arr = np.array(img, dtype=np.uint8)
    faint = arr[..., 3] < 16
    if faint.any():
        arr[faint, 0] = GREEN_SOLID[0]
        arr[faint, 1] = GREEN_SOLID[1]
        arr[faint, 2] = GREEN_SOLID[2]
    return Image.fromarray(arr, "RGBA")


def render_icon(size):
    """按目标像素尺寸单独渲染一枚图标。"""
    p = SPEC[size]
    icon = build_background(size, p["style"], p["ss"])

    if size >= 48:
        alpha = glyph_smooth(max(1, int(round(size * p["ink"]))), weight=p["weight"])
    else:
        alpha = glyph_direct(size, p["ink"], weight=p["weight"])
    alpha = sharpen_alpha(alpha, p["squash"])

    gw, gh = alpha.size
    x = (size - gw) // 2
    y = (size - gh) // 2
    white = Image.new("RGBA", (gw, gh), (255, 255, 255, 0))
    white.putalpha(alpha)
    icon.alpha_composite(white, (x, y))
    return _clean_transparent_rgb(icon)


# ----------------------------------------------------------------------------
# ICO 容器（手工拼装，每帧 PNG 压缩）
# ----------------------------------------------------------------------------
def build_ico(path, images):
    frames = []
    for img in images:
        buf = io.BytesIO()
        img.save(buf, format="PNG", optimize=True)
        frames.append((img.size[0], buf.getvalue()))

    header = struct.pack("<HHH", 0, 1, len(frames))
    entry_size = 16
    offset = 6 + entry_size * len(frames)
    entries, blobs = b"", b""
    for dim, data in frames:
        w = 0 if dim >= 256 else dim
        h = 0 if dim >= 256 else dim
        entries += struct.pack(
            "<BBBBHHII", w, h, 0, 0, 1, 32, len(data), offset
        )
        blobs += data
        offset += len(data)

    with open(path, "wb") as fh:
        fh.write(header + entries + blobs)
    return [d for d, _ in frames]


# ----------------------------------------------------------------------------
# 预览图
# ----------------------------------------------------------------------------
def build_preview(icons, path):
    pad = 26
    gap = 30
    label_gap = 9
    label_h = 22
    header_h = 26
    zoom = 8
    zoom_sizes = [16, 20, 24, 32]

    mono = font_at(15)
    tiny = font_at(14)

    def row_width(sizes, spacing):
        return pad * 2 + sum(sizes) + spacing * (len(sizes) - 1)

    real_row_h = header_h + max(SIZES) + 18 + label_h
    zoom_row_h = header_h + max(zoom_sizes) * zoom + 18 + label_h
    total_w = max(row_width(SIZES, gap), row_width([s * zoom for s in zoom_sizes], gap))
    total_h = pad * 2 + real_row_h + gap + real_row_h + gap + zoom_row_h

    canvas = Image.new("RGBA", (total_w, total_h), (255, 255, 255, 255))
    draw = ImageDraw.Draw(canvas)

    def real_row(y0, bg, title):
        draw.rectangle([0, y0, total_w, y0 + real_row_h], fill=bg)
        fg = (0x4F, 0x55, 0x5E) if bg[0] > 128 else (0xD8, 0xDB, 0xE0)
        draw.text((pad, y0 + 6), title, font=tiny, fill=fg)
        icon_top = y0 + header_h
        x = pad
        for s in SIZES:
            img = icons[s]
            cy = icon_top + (max(SIZES) - s) // 2
            canvas.alpha_composite(img, (x, cy))
            label = "%dpx" % s
            lw = draw.textlength(label, font=mono)
            draw.text((x + s / 2 - lw / 2, icon_top + max(SIZES) + 6), label, font=mono, fill=fg)
            x += s + gap

    y = pad
    real_row(y, (255, 255, 255, 255), "浅色背景 · 实际尺寸（px 数标在下方）")
    y += real_row_h + gap
    real_row(y, DARK_BG + (255,), "深色背景 #1F2329 · 实际尺寸")
    y += real_row_h + gap

    # 8 倍放大校验条（最近邻，看真实像素）
    draw.rectangle([0, y, total_w, y + zoom_row_h], fill=DARK_BG + (255,))
    draw.text((pad, y + 6), "像素级校验 · 16/20/24/32px 放大 8 倍（最近邻）",
              font=tiny, fill=(0xD8, 0xDB, 0xE0))
    x = pad
    icon_top = y + header_h
    for s in zoom_sizes:
        big = icons[s].resize((s * zoom, s * zoom), Image.NEAREST)
        canvas.alpha_composite(big, (x, icon_top))
        label = "%dpx  ×%d" % (s, zoom)
        lw = draw.textlength(label, font=mono)
        draw.text((x + s * zoom / 2 - lw / 2, icon_top + s * zoom + 6), label,
                  font=mono, fill=(0xD8, 0xDB, 0xE0))
        x += s * zoom + gap

    canvas.convert("RGB").save(path, format="PNG")


# ----------------------------------------------------------------------------
def main():
    icons = {s: render_icon(s) for s in SIZES}

    app_png = os.path.join(HERE, "app.png")
    icons[256].save(app_png, format="PNG")

    ico = os.path.join(HERE, "app.ico")
    sizes = build_ico(ico, [icons[s] for s in SIZES])
    print("font      :", FONT_PATH, "index", FONT_INDEX)
    print("app.ico   :", ico, sizes)
    print("app.png   :", app_png)

    preview = os.path.join(HERE, "icon-preview.png")
    build_preview(icons, preview)
    print("preview   :", preview)

    print("brand     : base %s, gradient %s -> %s" % (
        _hex(GREEN_SOLID), _hex(GREEN_LIGHT), _hex(GREEN_DARK)))


if __name__ == "__main__":
    main()
