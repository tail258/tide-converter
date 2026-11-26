from dataclasses import dataclass
import math

import cv2
import numpy as np


@dataclass
class InkLine:
    x: int
    y: int
    mask: np.ndarray
    groups: list[tuple[int, int]]

    @property
    def center_y(self):
        return self.y + (self.mask.shape[0] - 1) / 2


def spans(active):
    edges = np.flatnonzero(np.diff(np.r_[False, active, False]))
    return list(zip(edges[::2], edges[1::2]))


def glyph_groups(mask):
    groups = []
    height = mask.shape[0]
    for left, right in spans(mask.any(axis=0)):
        if groups:
            first, previous = groups[-1]
            narrow = min(previous - first, right - left) <= max(2, .22 * height)
            if narrow and left - previous <= max(1, .12 * height) and right - first <= .75 * height:
                groups[-1] = (first, right)
                continue
        groups.append((left, right))
    return groups


def detect_lines(seed, offset_x, offset_y, scale):
    x, y, width, height = cv2.boundingRect(np.uint8(seed))
    if not width:
        return []
    seed = seed[y:y + height, x:x + width]
    count, labels, stats, centers = cv2.connectedComponentsWithStats(np.uint8(seed), connectivity=8)
    ys, xs = np.nonzero(seed)
    centered_x = xs - (width - 1) / 2
    pad = math.ceil(width * math.tan(math.radians(8)) / 2) + 3
    projection = np.zeros(height + 2 * pad)
    best_score, slope = -1.0, 0.0
    kernel = np.array([1, 2, 3, 2, 1]) / 9
    # Project ink along candidate baselines so tilted lines can still separate.
    for angle in (0, -1, 1, -2, 2, -3, 3, -4, 4, -5, 5, -6, 6, -7, 7, -8, 8):
        candidate = math.tan(math.radians(angle))
        rows = np.rint(ys - centered_x * candidate).astype(np.intp) + pad
        profile = np.convolve(np.bincount(rows, minlength=len(projection)), kernel, mode='same')
        score = float(profile @ profile)
        if score > best_score:
            projection, best_score, slope = profile, score, candidate

    bands = []
    for top, bottom in spans(projection >= max(1.1, .075 * projection.max())):
        if bands and top - bands[-1][1] <= max(2, round(2 * scale)):
            bands[-1] = (bands[-1][0], bottom)
        else:
            bands.append((top, bottom))
    substantial = [(top, bottom) for top, bottom in bands if bottom - top >= max(3, round(4 * scale))]
    substantial = substantial or [(0, len(projection))]

    component_y = centers[1:, 1] - (centers[1:, 0] - (width - 1) / 2) * slope + pad
    band_centers = np.array([(top + bottom - 1) / 2 for top, bottom in substantial])
    assignments = np.r_[-1, np.argmin(abs(component_y[:, None] - band_centers), axis=1)]
    lines = []
    for index in range(len(substantial)):
        members = np.flatnonzero(assignments == index)
        if not members.size:
            continue
        boxes = stats[members]
        left, top = boxes[:, :2].min(axis=0)
        right, bottom = (boxes[:, :2] + boxes[:, 2:4]).max(axis=0)
        lookup = np.zeros(count, bool)
        lookup[members] = True
        mask = lookup[labels[top:bottom, left:right]]
        lines.append(InkLine(int(offset_x + x + left), int(offset_y + y + top), mask, glyph_groups(mask)))
    return sorted(lines, key=lambda line: line.center_y)


def detect_layout(visible, regions, scale):
    remaining = visible.copy()
    height, width = remaining.shape
    blocks = []
    for kind, polygon in regions:
        if kind != 'select':
            continue
        x, y, w, h = cv2.boundingRect(polygon)
        left, top = max(0, x), max(0, y)
        right, bottom = min(width, x + w), min(height, y + h)
        if right <= left or bottom <= top:
            continue
        patch = remaining[top:bottom, left:right]
        inside = np.zeros(patch.shape, np.uint8)
        cv2.fillPoly(inside, [polygon - np.int32([left, top])], 1)
        seed = patch & inside.astype(bool)
        patch[seed] = False
        lines = detect_lines(seed, left, top, scale)
        if lines:
            blocks.append(lines)
    if remaining.any():
        blocks.append(detect_lines(remaining, 0, 0, scale))
    return blocks


def active_blocks(blocks, values):
    spacing, bounce, line_spacing, tilt = values
    return [
        lines for lines in blocks
        if tilt or (line_spacing and len(lines) > 1)
        or ((spacing or bounce) and any(len(line.groups) > 1 for line in lines))
    ]


def layout_seed_mask(shape, blocks):
    result = np.zeros(shape, bool)
    for lines in blocks:
        for line in lines:
            height, width = line.mask.shape
            result[line.y:line.y + height, line.x:line.x + width] |= line.mask
    return result


def centered_steps(gaps, change, minimum):
    steps = np.maximum(gaps + change, minimum) - gaps
    positions = np.r_[0, np.cumsum(steps)]
    return positions - positions[-1] / 2


def line_source(signal, line, origin, brush):
    x, y = line.x - origin[0], line.y - origin[1]
    radius = brush.shape[0] // 2
    left, top = max(0, x - radius), max(0, y - radius)
    right = min(signal.shape[1], x + line.mask.shape[1] + radius)
    bottom = min(signal.shape[0], y + line.mask.shape[0] + radius)
    mask = np.zeros((bottom - top, right - left), np.uint8)
    mask[y - top:y - top + line.mask.shape[0], x - left:x - left + line.mask.shape[1]] = line.mask
    area = np.s_[top:bottom, left:right]
    mask = cv2.dilate(mask, brush).astype(bool)
    return area, left, top, mask, signal[area] * mask[:, :, None]


def place_line(source, line, target_shape, origin, values, index, delta_y, fit_y):
    _, left, top, _, ink = source
    char_spacing, bounce, _, tilt = values
    group_edges = np.array(line.groups, dtype=float)
    gaps = group_edges[1:, 0] - group_edges[:-1, 1]
    count = len(group_edges)
    if char_spacing:
        shifts = centered_steps(gaps, char_spacing, 1)
    else:
        shifts = np.zeros(count)
    heights = np.sin(np.arange(count) * (2 * np.pi / 5) + index * .61)
    heights = (heights - heights.mean()) * bounce
    matrix = cv2.getRotationMatrix2D((left + (ink.shape[1] - 1) / 2, line.center_y - origin[1]), tilt, 1)
    rotation = matrix[:, :2]
    matrix[1, 2] += delta_y

    if not char_spacing and not bounce:
        edges = [0, ink.shape[1]]
        shifts = heights = [0.0]
    else:
        split = ((group_edges[:-1, 1] + group_edges[1:, 0]) / 2).astype(int)
        edges = [0, *(split + line.x - origin[0] - left), ink.shape[1]]

    pieces = []
    for start, stop, dx, dy in zip(edges[:-1], edges[1:], shifts, heights):
        patch = ink[:, start:stop]
        col, row, width, height = cv2.boundingRect(np.uint8(np.any(patch > 0, axis=2)))
        if not width:
            continue
        xy = np.array([left + start + col, top + row])
        offset = rotation @ (xy + [dx, dy]) + matrix[:, 2]
        corners = np.array([[0, 0], [width - 1, 0], [0, height - 1], [width - 1, height - 1]])
        mapped = corners @ rotation.T + offset
        lower = np.floor(mapped.min(axis=0)).astype(int)
        upper = np.ceil(mapped.max(axis=0)).astype(int) + 1
        pieces.append((patch[row:row + height, col:col + width], offset, lower, upper))

    if not pieces:
        return []
    bounds = []
    for axis, limit in enumerate(target_shape[::-1]):
        lower = min(piece[2][axis] for piece in pieces)
        upper = max(piece[3][axis] for piece in pieces)
        if upper - lower > limit:
            return None
        if axis == 1 and not fit_y and (lower < 0 or upper > limit):
            return None
        bounds.append(min(max(0, -lower), limit - upper))
    adjustment = np.array(bounds)
    placed = []
    for patch, offset, lower, upper in pieces:
        left, top = np.maximum(0, lower + adjustment - 1)
        right, bottom = np.minimum(target_shape[::-1], upper + adjustment + 1)
        affine = np.column_stack((rotation, offset + adjustment - [left, top]))
        tile = cv2.warpAffine(patch, affine, (int(right - left), int(bottom - top)), flags=cv2.INTER_LINEAR)
        placed.append((np.s_[top:bottom, left:right], tile))
    return placed


def apply_layout(signal, blocks, blocked, origin, brush, values):
    result = signal.copy()
    occupied = np.any(signal > 12, axis=2)
    adjusted = np.zeros(occupied.shape, bool)
    for lines in blocks:
        sources = [line_source(signal, line, origin, brush) for line in lines]
        available = occupied.copy()
        for area, _, _, mask, _ in sources:
            available[area] &= ~mask
        available |= blocked
        gaps = np.diff([line.center_y for line in lines])
        placed = None
        fit_y = not (len(lines) > 1 and values[2])
        # Keep the group together when there is less room than the sliders request.
        for amount in (1.0, .75, .5, .25, .125):
            scaled_values = tuple(value * amount for value in values)
            deltas = centered_steps(gaps, scaled_values[2], gaps * .72)
            deltas -= deltas[0]
            tiles = []
            taken = available.copy()
            for index, (source, line, delta) in enumerate(zip(sources, lines, deltas)):
                parts = place_line(source, line, signal.shape[:2], origin, scaled_values, index, delta, fit_y)
                if parts is None:
                    break
                foreground = [(area, np.any(tile > 12, axis=2)) for area, tile in parts]
                if any(np.any(ink & taken[area]) for area, ink in foreground):
                    break
                for area, ink in foreground:
                    taken[area] |= ink
                tiles.extend(parts)
            else:
                placed = tiles
                break
        if placed is None:
            continue
        occupied = taken & ~blocked
        for area, _, _, mask, _ in sources:
            result[area][mask] = 0
            adjusted[area] |= mask
        for area, tile in placed:
            np.maximum(result[area], tile, out=result[area])
    return result, adjusted
