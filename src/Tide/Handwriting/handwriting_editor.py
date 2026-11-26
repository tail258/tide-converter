import argparse
import base64
import json
import math
import os
from pathlib import Path
import tempfile
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
import zlib

try:
    import cv2
    import numpy as np
    from PIL import Image, ImageOps, ImageTk
except ImportError as error:
    raise SystemExit(f"缺少依赖：{error}\n请运行 python -m pip install -r requirements.txt")

from handwriting_layout import active_blocks, apply_layout, detect_layout, layout_seed_mask


WINDOW_TITLE = '潮汐转档 · 手写笔迹编辑'
PROFILE_PATH = Path(__file__).with_name("form_profile.json")
DEFAULT_EFFECT = (0, 0, 1.0, 0.0, 0, 0, 0, 0)
EFFECT_CONTROLS = (
    ('横移（px）', 'dx', -24, 24, 1), ('纵移（px）', 'dy', -24, 24, 1),
    ('局部偏移', 'variation', 0, 4, .1), ('线条粗细', 'weight', -1.5, 1.5, .1),
    ('字间距（px）', 'char-spacing', -4, 8, .5), ('文字起伏（px）', 'bounce', 0, 8, .5),
    ('行间距（px）', 'line-spacing', -12, 24, 1), ('行倾斜（°）', 'tilt', -6, 6, .25),
)
GREEN = (47, 152, 31)
ORANGE = (25, 156, 240)


def open_image(path):
    with Image.open(path) as opened:
        if opened.format != 'JPEG':
            raise ValueError('请选择 JPG 或 JPEG 文件。')
        oriented = ImageOps.exif_transpose(opened).convert('RGB')
        return cv2.cvtColor(np.asarray(oriented), cv2.COLOR_RGB2BGR)


def save_jpeg(path, image, original):
    path = Path(path)
    if path.suffix.lower() not in {'.jpg', '.jpeg'}:
        raise ValueError('输出文件名必须以 .jpg 或 .jpeg 结尾。')
    if path.resolve() == original.resolve() or (path.exists() and path.samefile(original)):
        raise ValueError('请选择与原图不同的文件名。')
    with tempfile.NamedTemporaryFile(dir=path.parent, suffix='.jpg', delete=False) as handle:
        temporary = Path(handle.name)
    try:
        rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
        Image.fromarray(rgb).save(temporary, quality=97, subsampling=0)
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def matching_feature(gray):
    smooth = cv2.GaussianBlur(gray, (0, 0), 2.2)
    return cv2.subtract(smooth, gray)


def recognize_form(image):
    with PROFILE_PATH.open(encoding='utf-8') as handle:
        profile = json.load(handle)
    width, height = profile['size']
    gray = cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)
    canonical = cv2.resize(gray, (width, height), interpolation=cv2.INTER_AREA)
    feature = matching_feature(canonical)

    references, matches = [], []
    for anchor in profile['anchors']:
        x, y, w, h = anchor['rect']
        pixels = zlib.decompress(base64.b64decode(anchor['feature']))
        template = np.frombuffer(pixels, np.uint8).reshape(h, w)
        left, top = max(0, x - 85), max(0, y - 105)
        right, bottom = min(width, x + w + 85), min(height, y + h + 105)
        window = feature[top:bottom, left:right]
        best_score, best_point = 0.0, None
        for scale in (1.0, .96, 1.04, .92, 1.08, .88, 1.12):
            scaled = cv2.resize(template, None, fx=scale, fy=scale, interpolation=cv2.INTER_LINEAR)
            scores = cv2.matchTemplate(window, scaled, cv2.TM_CCOEFF_NORMED)
            _, score, _, (sx, sy) = cv2.minMaxLoc(scores)
            if score > best_score:
                best_score = score
                best_point = (left + sx + scaled.shape[1] / 2, top + sy + scaled.shape[0] / 2)
        if best_score >= .48:
            references.append((x + w / 2, y + h / 2))
            matches.append(best_point)

    if len(matches) < 5:
        return []
    matrix, inliers = cv2.estimateAffine2D(
        np.float32(references), np.float32(matches), ransacReprojThreshold=4.5,
    )
    if matrix is None or int(inliers.sum()) < 5:
        return []
    stretches = np.linalg.svd(matrix[:, :2], compute_uv=False)
    if np.linalg.det(matrix[:, :2]) <= 0 or stretches[0] > 1.32 or stretches[1] < .75:
        return []

    image_height, image_width = image.shape[:2]
    scale = np.array([image_width / width, image_height / height])
    regions = []
    for region in profile['regions']:
        polygon = np.float32([region['points']])
        aligned = cv2.transform(polygon, matrix)[0] * scale
        regions.append((region['kind'], np.rint(aligned).astype(np.int32)))
    return regions


def find_ink(image):
    gray = cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)
    width = image.shape[1]
    paper_size = max(9, min(45, round(width * 17 / 764) | 1))
    kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (paper_size, paper_size))
    background = cv2.morphologyEx(gray, cv2.MORPH_CLOSE, kernel)
    contrast = cv2.subtract(background, gray)
    seeds = np.uint8(contrast >= 23)
    _, labels, stats, _ = cv2.connectedComponentsWithStats(seeds, connectivity=8)
    minimum = max(2, round((width / 764) ** 2 * 2))
    keep = stats[:, cv2.CC_STAT_AREA] >= minimum
    keep[0] = False
    return keep[labels], contrast


def region_masks(shape, regions):
    selected = np.zeros(shape, np.uint8)
    protected = np.zeros_like(selected)
    for kind, polygon in regions:
        target = protected if kind == 'protect' else selected
        cv2.fillPoly(target, [polygon], 1)
    return selected.astype(bool), protected.astype(bool)


def show_regions(image, regions, ink, protected):
    overlay = image.copy()
    if ink.any():
        highlight = cv2.dilate(np.uint8(ink), np.ones((3, 3), np.uint8)).astype(bool)
        highlight &= ~protected
        overlay[highlight] = np.rint(image[highlight] * .32 + np.array(GREEN) * .68)
    for kind, polygon in regions:
        if kind == 'protect':
            cv2.polylines(overlay, [polygon], True, ORANGE, 1, cv2.LINE_AA)
    overlay[protected] = np.rint(overlay[protected] * .96 + np.array(ORANGE) * .04)
    for kind, polygon in regions:
        if kind == 'select':
            cv2.polylines(overlay, [polygon], True, GREEN, 1, cv2.LINE_AA)
    return overlay


def image_scale(width):
    return max(.65, min(4.0, width / 764))


def edit_ink(image, ink, contrast, selected, protected, values, layout=None):
    dx, dy, variation, weight = values[:4]
    visible_ink = ink & selected & ~protected
    if not visible_ink.any() or not any(values):
        return image.copy()

    scale = image_scale(image.shape[1])
    radius = max(1, round(scale))
    brush = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (radius * 2 + 1, radius * 2 + 1))
    layout_values = values[4:] or DEFAULT_EFFECT[4:]
    blocks = []
    layout_margin = 0
    if any(layout_values):
        if layout is None:
            layout = detect_layout(visible_ink, (), scale)
        blocks = active_blocks(layout, layout_values)
        if not any(values[:4]):
            if not blocks:
                return image.copy()
            visible_ink = layout_seed_mask(visible_ink.shape, blocks)
        for lines in blocks:
            char_spacing, bounce, line_spacing, tilt = layout_values
            max_line_width = max(line.mask.shape[1] for line in lines)
            max_groups = max(len(line.groups) for line in lines)
            shift = abs(char_spacing) * (max_groups - 1) / 2
            rise = abs(line_spacing) * (len(lines) - 1) + 2 * bounce
            layout_margin = max(layout_margin, max(shift, rise) + math.sin(math.radians(abs(tilt))) * max_line_width / 2)
    x, y, width, height = cv2.boundingRect(np.uint8(visible_ink))
    margin = math.ceil(max(abs(dx), abs(dy)) + (variation + abs(weight) + 8) * scale + layout_margin)
    left, top = max(0, x - margin), max(0, y - margin)
    right, bottom = min(image.shape[1], x + width + margin), min(image.shape[0], y + height + margin)
    crop = np.s_[top:bottom, left:right]

    patch = image[crop]
    allowed = selected[crop] & ~protected[crop]
    seeds = visible_ink[crop]
    other_ink = ink[crop] & ~seeds
    blocked = protected[crop] | cv2.dilate(np.uint8(other_ink), brush).astype(bool)
    erase = cv2.dilate(np.uint8(seeds), brush).astype(bool) & allowed
    if blocks:
        erase &= ~blocked
    paper = cv2.inpaint(patch, np.uint8(erase), max(2.5, 2.5 * scale), cv2.INPAINT_TELEA)
    signal = np.maximum(paper.astype(np.float32) - patch.astype(np.float32), 0)
    signal *= (erase & ((contrast[crop] >= 5) | seeds))[:, :, None]
    if blocks:
        signal, adjusted = apply_layout(signal, blocks, blocked, (left, top), brush, layout_values)
        if not any(values[:4]):
            signal[erase & ~adjusted] = 0
            erase &= adjusted

    weight_px = abs(weight) * scale
    if weight_px:
        morph = cv2.dilate if weight > 0 else cv2.erode
        steps = int(weight_px)
        if steps:
            signal = morph(signal, np.uint8([[0, 1, 0], [1, 1, 1], [0, 1, 0]]), iterations=steps)
        fraction = weight_px - steps
        if fraction:
            neighbor = morph(signal, np.uint8([[0, 1, 0], [1, 1, 1], [0, 1, 0]]))
            signal = cv2.addWeighted(signal, 1 - fraction, neighbor, fraction, 0)

    moved = signal
    if dx or dy or variation:
        grid_y, grid_x = np.indices(patch.shape[:2], dtype=np.float32)
        page_x, page_y = (grid_x + left) / scale, (grid_y + top) / scale
        displacement = variation * scale
        map_x = grid_x - dx - displacement * (.65 * np.sin(page_x / 8 + page_y / 13) + .35 * np.sin(page_y / 5.8))
        map_y = grid_y - dy - displacement * (.65 * np.sin(page_y / 9 - page_x / 12) + .35 * np.sin(page_x / 6.2))
        moved = cv2.remap(signal, map_x, map_y, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
    moved[blocked] = 0
    paper[erase & blocked] = patch[erase & blocked]
    paper[~erase] = patch[~erase]
    result = image.copy()
    result[crop] = np.uint8(np.clip(np.rint(paper - moved), 0, 255))
    return result


class Editor:
    def __init__(self, root):
        self.root = root
        self.root.title(WINDOW_TITLE)
        self.root.geometry('1110x900')
        self.root.minsize(880, 590)
        self.path = None
        self.image = None
        self.regions = []
        self.history = []
        self.effect_cache = None
        self.overlay_cache = None
        self.selection_cache = None
        self.layout_cache = None
        self.pending = None
        self.photo = None
        self.zoom = 1.0
        self.fit = True
        self.points = []

        self.view = tk.StringVar(value='识别预览')
        self.mark_kind = tk.StringVar(value='框选手写')
        self.status = tk.StringVar(value='打开一张 JPG，开始编辑。')
        self.sliders = [tk.DoubleVar(value=value) for value in DEFAULT_EFFECT]

        toolbar = ttk.Frame(root, padding=(12, 10, 12, 4))
        toolbar.pack(fill='x')
        ttk.Button(toolbar, text='打开 JPG', command=self.choose_image).pack(side='left')
        ttk.Button(toolbar, text='识别报告版式', command=self.auto_select).pack(side='left', padx=(6, 15))
        for name in ('原图', '识别预览', '修改效果'):
            ttk.Radiobutton(toolbar, text=name, value=name, variable=self.view, command=self.queue_render).pack(side='left', padx=4)
        ttk.Button(toolbar, text='导出 JPG', command=self.save).pack(side='right')
        ttk.Button(toolbar, text='适合窗口', command=self.fit_image).pack(side='right', padx=6)
        ttk.Button(toolbar, text='放大', width=5, command=lambda: self.change_zoom(1.4)).pack(side='right')
        ttk.Button(toolbar, text='缩小', width=5, command=lambda: self.change_zoom(1 / 1.4)).pack(side='right', padx=4)

        markbar = ttk.Frame(root, padding=(12, 4, 12, 4))
        markbar.pack(fill='x')
        ttk.Label(markbar, text='添加选区').pack(side='left', padx=(0, 6))
        modes = ('框选手写', '圈选手写', '框选保护', '圈选保护')
        ttk.Combobox(markbar, textvariable=self.mark_kind, values=modes, state='readonly', width=12).pack(side='left')
        ttk.Button(markbar, text='撤销选区', command=self.undo).pack(side='left', padx=(6, 0))
        ttk.Button(markbar, text='清空选区', command=self.clear).pack(side='left', padx=6)
        ttk.Label(markbar, text='绿色为待修改笔迹，橙色为保护区。').pack(side='left', padx=(10, 0))

        controls = ttk.Frame(root, padding=(12, 2, 12, 8))
        controls.pack(fill='x')
        for index, (name, _, low, high, resolution) in enumerate(EFFECT_CONTROLS):
            row, col = divmod(index, 4)
            controls.columnconfigure(col, weight=1, uniform='effect')
            column = ttk.Frame(controls)
            column.grid(row=row, column=col, sticky='ew', padx=(0, 12), pady=(0, 3))
            ttk.Label(column, text=name).pack(anchor='w')
            tk.Scale(
                column, orient='horizontal', from_=low, to=high, resolution=resolution,
                variable=self.sliders[index], highlightthickness=0, command=self.changed_effect,
            ).pack(fill='x')
        ttk.Button(controls, text='参数归零', command=self.zero).grid(row=0, column=4, rowspan=2)

        viewport = ttk.Frame(root, padding=(12, 0, 12, 0))
        viewport.pack(fill='both', expand=True)
        viewport.rowconfigure(0, weight=1)
        viewport.columnconfigure(0, weight=1)
        self.canvas = tk.Canvas(viewport, background='#404e5b', highlightthickness=0, cursor='crosshair')
        self.canvas.grid(row=0, column=0, sticky='nsew')
        scrollbar_y = ttk.Scrollbar(viewport, orient='vertical', command=self.canvas.yview)
        scrollbar_y.grid(row=0, column=1, sticky='ns')
        scrollbar_x = ttk.Scrollbar(viewport, orient='horizontal', command=self.canvas.xview)
        scrollbar_x.grid(row=1, column=0, sticky='ew')
        self.canvas.configure(xscrollcommand=scrollbar_x.set, yscrollcommand=scrollbar_y.set)
        self.canvas.bind('<Configure>', lambda _: self.queue_render() if self.fit else None)
        self.canvas.bind('<ButtonPress-1>', self.start_mark)
        self.canvas.bind('<B1-Motion>', self.move_mark)
        self.canvas.bind('<ButtonRelease-1>', self.finish_mark)
        self.canvas.bind('<MouseWheel>', lambda event: self.canvas.yview_scroll(-int(event.delta / 120) * 3, 'units'))
        self.canvas.bind('<Control-MouseWheel>', self.wheel_zoom)
        root.bind('<Control-o>', lambda _: self.choose_image())
        root.bind('<Control-z>', lambda _: self.undo())
        root.bind('<Control-s>', lambda _: self.save())
        ttk.Label(root, textvariable=self.status, padding=(12, 6)).pack(anchor='w')

    def choose_image(self):
        name = filedialog.askopenfilename(title='打开 JPG', filetypes=[('JPEG', '*.jpg *.jpeg'), ('所有文件', '*.*')])
        if name:
            self.load(Path(name))

    def load(self, path):
        try:
            image = open_image(path)
            ink, contrast = find_ink(image)
            regions = recognize_form(image)
        except (OSError, ValueError, cv2.error) as error:
            messagebox.showerror('无法打开图片', str(error))
            return
        self.path, self.image = path, image
        self.root.title(f'{WINDOW_TITLE} · {path.name}')
        self.ink, self.contrast = ink, contrast
        self.history.clear()
        self.regions = regions
        self.fit = True
        self.view.set('识别预览')
        self.regions_changed()
        if not regions:
            self.status.set('未匹配内置报告版式。请框选或圈选手写区，再预览效果。')

    def auto_select(self):
        if self.image is None:
            return
        regions = recognize_form(self.image)
        if not regions:
            self.status.set('未匹配内置报告版式。请手动标记手写区。')
            return
        self.history.append(self.regions)
        self.regions = regions
        self.view.set('识别预览')
        self.regions_changed()

    def regions_changed(self):
        self.selection_cache = None
        self.layout_cache = None
        self.overlay_cache = None
        self.effect_cache = None
        selected, protected = self.masks()
        count = int(np.count_nonzero(self.ink & selected & ~protected))
        self.status.set(f'{self.path.name}   |   已选中 {count:,} 个笔迹像素。可添加手写区或保护区。')
        self.queue_render()

    def masks(self):
        if self.selection_cache is None:
            self.selection_cache = region_masks(self.image.shape[:2], self.regions)
        return self.selection_cache

    def undo(self):
        if self.history:
            self.regions = self.history.pop()
            self.view.set('识别预览')
            self.regions_changed()

    def clear(self):
        if self.regions:
            self.history.append(self.regions)
            self.regions = []
            self.view.set('识别预览')
            self.regions_changed()

    def fit_image(self):
        self.fit = True
        self.queue_render()

    def change_zoom(self, factor):
        self.fit = False
        self.zoom = min(5.0, max(.12, self.zoom * factor))
        self.queue_render()

    def wheel_zoom(self, event):
        self.change_zoom(1.25 if event.delta > 0 else .8)
        return 'break'

    def zero(self):
        for slider in self.sliders:
            slider.set(0)
        self.changed_effect()

    def changed_effect(self, _=None):
        if self.image is not None:
            self.effect_cache = None
            self.view.set('修改效果')
            self.queue_render(delay=140)

    def preview(self):
        if self.effect_cache is None:
            selected, protected = self.masks()
            values = tuple(slider.get() for slider in self.sliders)
            if any(values[4:]) and self.layout_cache is None:
                self.layout_cache = detect_layout(self.ink & selected & ~protected, self.regions, image_scale(self.image.shape[1]))
            self.effect_cache = edit_ink(self.image, self.ink, self.contrast, selected, protected, values, self.layout_cache)
        return self.effect_cache

    def queue_render(self, delay=30):
        if self.pending is not None:
            self.root.after_cancel(self.pending)
        self.pending = self.root.after(delay, self.render)

    def render(self):
        self.pending = None
        if self.image is None or self.points:
            return
        selected_view = self.view.get()
        preview = self.image
        if selected_view == '识别预览':
            if self.overlay_cache is None:
                selected, protected = self.masks()
                self.overlay_cache = show_regions(self.image, self.regions, selected & self.ink & ~protected, protected)
            preview = self.overlay_cache
        elif selected_view == '修改效果':
            preview = self.preview()
        height, width = preview.shape[:2]
        if self.fit:
            self.zoom = min(1.0, max(.05, min((self.canvas.winfo_width() - 3) / width, (self.canvas.winfo_height() - 3) / height)))
        display_width, display_height = max(1, round(width * self.zoom)), max(1, round(height * self.zoom))
        if (display_width, display_height) != (width, height):
            method = cv2.INTER_AREA if self.zoom < 1 else cv2.INTER_NEAREST
            preview = cv2.resize(preview, (display_width, display_height), interpolation=method)
        self.photo = ImageTk.PhotoImage(Image.fromarray(cv2.cvtColor(preview, cv2.COLOR_BGR2RGB)))
        self.canvas.delete('picture')
        self.offset_x = max(0, (self.canvas.winfo_width() - display_width) // 2)
        self.offset_y = max(0, (self.canvas.winfo_height() - display_height) // 2)
        self.canvas.create_image(self.offset_x, self.offset_y, anchor='nw', image=self.photo, tags='picture')
        self.canvas.configure(scrollregion=(0, 0, max(self.canvas.winfo_width(), display_width), max(self.canvas.winfo_height(), display_height)))

    def start_mark(self, event):
        if self.photo is None:
            return
        x, y = self.canvas.canvasx(event.x), self.canvas.canvasy(event.y)
        if self.offset_x <= x < self.offset_x + self.photo.width() and self.offset_y <= y < self.offset_y + self.photo.height():
            self.points = [(x, y)]

    def move_mark(self, event):
        if not self.points:
            return
        x, y = self.canvas.canvasx(event.x), self.canvas.canvasy(event.y)
        x = min(max(x, self.offset_x), self.offset_x + self.photo.width() - 1)
        y = min(max(y, self.offset_y), self.offset_y + self.photo.height() - 1)
        self.canvas.delete('mark')
        color = '#f5a735' if '保护' in self.mark_kind.get() else '#4bd638'
        if '框选' in self.mark_kind.get():
            self.points[1:] = [(x, y)]
            self.canvas.create_rectangle(*self.points[0], x, y, outline=color, width=2, tags='mark')
        else:
            self.points.append((x, y))
            self.canvas.create_line(*self.points, fill=color, width=2, tags='mark')

    def finish_mark(self, event):
        if not self.points:
            return
        self.move_mark(event)
        points, self.points = self.points, []
        self.canvas.delete('mark')
        if '框选' in self.mark_kind.get():
            (x1, y1), (x2, y2) = points
            points = [(x1, y1), (x2, y1), (x2, y2), (x1, y2)]
        polygon = np.rint((np.array(points) - (self.offset_x, self.offset_y)) / self.zoom).astype(np.int32)
        if len(polygon) < 3 or cv2.contourArea(polygon) < 1:
            self.queue_render()
            return
        kind = 'protect' if '保护' in self.mark_kind.get() else 'select'
        self.history.append(self.regions)
        self.regions = [*self.regions, (kind, polygon)]
        self.view.set('识别预览')
        self.regions_changed()

    def save(self):
        if self.path is None:
            return
        selected, protected = self.masks()
        if not np.any(self.ink & selected & ~protected):
            messagebox.showinfo('没有选中笔迹', '请先框选或圈选要修改的手写笔迹。')
            return
        name = filedialog.asksaveasfilename(
            title='导出修改后的 JPG', initialdir=self.path.parent,
            initialfile=f'{self.path.stem}_笔迹修改.jpg', defaultextension='.jpg',
            filetypes=[('JPEG', '*.jpg *.jpeg')],
        )
        if name:
            try:
                save_jpeg(Path(name), self.preview(), self.path)
            except (OSError, ValueError, cv2.error) as error:
                messagebox.showerror('导出失败', str(error))
                return
            self.status.set(f'已导出 {name}')


def main():
    parser = argparse.ArgumentParser(description='编辑 JPG 中的手写笔迹')
    parser.add_argument('image', nargs='?', type=Path, help='输入 JPG 文件')
    parser.add_argument('--export', type=Path, help='对匹配内置报告的照片自动处理并导出 JPG')
    parser.add_argument('--overlay', type=Path, help='同时导出识别预览 PNG')
    for control, default in zip(EFFECT_CONTROLS, DEFAULT_EFFECT):
        name, flag, low, high, _ = control
        parser.add_argument(f'--{flag}', type=int if flag in {'dx', 'dy'} else float,
                            default=default, help=f'{name}，范围 {low} 到 {high}')
    parser.add_argument('--check', action='store_true', help='检查本地运行环境')
    args = parser.parse_args()
    if args.check:
        tk.Tcl()
        return
    if args.export is None:
        if args.overlay is not None:
            parser.error('--overlay 需与 --export 一起使用')
        root = tk.Tk()
        editor = Editor(root)
        if args.image is not None:
            editor.load(args.image)
        root.mainloop()
        return
    if args.image is None:
        parser.error('自动导出时请指定 JPG 文件')
    if args.overlay is not None and args.overlay.suffix.lower() != '.png':
        parser.error('识别预览的文件名需以 .png 结尾')
    values = tuple(getattr(args, flag.replace('-', '_')) for _, flag, _, _, _ in EFFECT_CONTROLS)
    for value, (name, _, low, high, _) in zip(values, EFFECT_CONTROLS):
        if not low <= value <= high:
            parser.error(f'{name}范围为 {low} 到 {high}')
    try:
        image = open_image(args.image)
        regions = recognize_form(image)
        if not regions:
            parser.error('未匹配内置报告版式，请打开图形界面手动标记。')
        ink, contrast = find_ink(image)
        selected, protected = region_masks(image.shape[:2], regions)
        if not np.any(ink & selected & ~protected):
            parser.error('未检测到可处理的笔迹。')
        layout = detect_layout(ink & selected & ~protected, regions, image_scale(image.shape[1])) if any(values[4:]) else None
        save_jpeg(args.export, edit_ink(image, ink, contrast, selected, protected, values, layout), args.image)
        if args.overlay is not None:
            overlay = show_regions(image, regions, ink & selected & ~protected, protected)
            Image.fromarray(cv2.cvtColor(overlay, cv2.COLOR_BGR2RGB)).save(args.overlay)
    except (OSError, ValueError, cv2.error) as error:
        parser.exit(1, f'{error}\n')


if __name__ == '__main__':
    main()
