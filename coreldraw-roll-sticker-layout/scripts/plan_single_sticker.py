#!/usr/bin/env python3
"""Рассчитать группы полных рядов для одной прямоугольной наклейки."""

import argparse
import json
import sys
import time
from dataclasses import dataclass
from decimal import Decimal, InvalidOperation, ROUND_CEILING
from pathlib import Path


UNITS = 10_000
MARKS = 50 * UNITS
MAX_SIDE_COLUMNS = 4


def units(value, field, *, positive=True, signed=False):
    number = Decimal(str(value))
    if not number.is_finite() or (not signed and number < 0) or (positive and number == 0):
        raise ValueError(f"Недопустимое значение поля {field}.")
    return int((number * UNITS).to_integral_value(rounding=ROUND_CEILING))


def mm(value):
    return value / UNITS


@dataclass(frozen=True)
class Grid:
    x: int
    y: int
    columns: int
    rows: int
    width: int
    height: int
    angle: int

    def count(self):
        return self.columns * self.rows

    def top(self, gap):
        return self.y + self.rows * (self.height + gap) - gap

    def json(self, gap):
        return {
            "x_mm": mm(self.x),
            "y_mm": mm(self.y),
            "columns": self.columns,
            "rows": self.rows,
            "step_x_mm": mm(self.width + gap),
            "step_y_mm": mm(self.height + gap),
            "angle_deg": self.angle,
        }


def fit(span, dimension, gap):
    return max(0, (span + gap) // (dimension + gap))


def width_splits(width, orientations, gap):
    """One full-width grid or two complementary stacks sharing the bottom edge."""
    for item in orientations:
        cols = fit(width, item[0], gap)
        if cols:
            yield ((cols, item),)
    if len(orientations) != 2:
        return
    for primary, side in (orientations, orientations[::-1]):
        available = fit(width - primary[0] - gap, side[0], gap)
        for side_columns in range(1, min(available, MAX_SIDE_COLUMNS) + 1):
            primary_columns = fit(width - side_columns * (side[0] + gap), primary[0], gap)
            yield ((primary_columns, primary), (side_columns, side))


def column_patterns(splits, height, gap, minimum=None):
    for split in splits:
        def count_at(h):
            return sum(cols * fit(h, item[1], gap) for cols, item in split)

        h = height
        if minimum is not None:
            # For each division of the width, stop at the first full row that
            # covers this order before comparing layouts at the selected height.
            if count_at(h) < minimum:
                continue
            lo = max(item[1] for _, item in split)
            while lo < h:
                mid = (lo + h) // 2
                if count_at(mid) >= minimum:
                    h = mid
                else:
                    lo = mid + 1
        stacks = [(cols, fit(h, item[1], gap), item) for cols, item in split]
        if any(rows == 0 for _, rows, _ in stacks):
            continue
        # Width splits already put the supplement on the right. Swapping them
        # here could turn the unlimited primary stack into the side stack.
        if len(stacks) == 2 and stacks[0][0] * stacks[0][1] < stacks[1][0] * stacks[1][1]:
            continue
        pattern = []
        x = 0
        for cols, rows, item in stacks:
            pattern.append(Grid(x, 0, cols, rows, *item))
            x += cols * (item[0] + gap)
        yield tuple(pattern)


def stepped_patterns(splits, height, gap):
    full_columns = {item[2]: cols for split in splits if len(split) == 1
                    for cols, item in split}
    for pattern in column_patterns(splits, height, gap):
        yield pattern
        if len(pattern) != 2:
            continue
        main, side = pattern
        # Continue complete rows of the main grid above the shorter side grid.
        # Mirroring vertically gives the same count, so align the top edges.
        columns = full_columns[main.angle] - main.columns
        rows = (main.top(gap) - side.top(gap)) // (main.height + gap)
        if columns > 0 and rows > 0:
            y = (main.rows - rows) * (main.height + gap)
            yield main, side, Grid(side.x, y, columns, rows, main.width, main.height, main.angle)


def preference(pattern):
    turned = sum(batch.count() for batch in pattern if batch.angle == 90)
    return turned, len(pattern), -pattern[0].count(), pattern[0].angle


def fullest(splits, height, gap):
    return min(stepped_patterns(splits, height, gap),
               key=lambda p: (-capacity(p), extent(p, gap), preference(p)), default=())


def extent(pattern, gap):
    return max(batch.top(gap) for batch in pattern)


def capacity(pattern):
    return sum(batch.count() for batch in pattern)


def block(pattern, repeats, min_height, gap):
    return {
        "height_mm": mm(max(min_height, extent(pattern, gap))),
        "count": capacity(pattern),
        "repeats": repeats,
        "grids": [batch.json(gap) for batch in pattern],
    }


def height_choices(splits, low, high, orientations, gap):
    """A stack can change only when another complete row fits."""
    levels = {low}
    for _, h, _ in orientations:
        step = h + gap
        levels.update(n * step - gap for n in range(fit(low, h, gap) + 1, fit(high, h, gap) + 1))
    previous = 0
    for h in sorted(levels):
        pattern = fullest(splits, h, gap)
        count = capacity(pattern)
        if count > previous:
            yield h, count, pattern
            previous = count


def repeat_fit(splits, low, high, orientations, gap, quantity, baseline):
    # Never increase the overrun just to remove the last page.
    choice = None
    for h, count, pattern in height_choices(splits, low, high, orientations, gap):
        repeats = (quantity + count - 1) // count
        total = count * repeats
        if total > baseline:
            continue
        score = (total - quantity, h * repeats, repeats)
        if choice is None or score < choice[0]:
            choice = (score, pattern, repeats)
    return choice


def layout(roll, low, high, orientations, gap, quantity, max_block, marks=MARKS, max_fill=True):
    width = roll - marks
    if width <= 0:
        raise ValueError("Ширина рулона должна быть больше суммы полей.")
    splits = list(width_splits(width, orientations, gap))
    full = fullest(splits, high, gap)
    if not full:
        return {"roll_mm": mm(roll), "working_width_mm": mm(width), "status": "не помещается"}

    per_block = capacity(full)
    compact = None
    if max_block:
        repeats = (quantity + per_block - 1) // per_block if quantity else 1
        patterns = [block(full, repeats, low, gap)]
    else:
        repeats, remaining = divmod(quantity, per_block)
        patterns = [block(full, repeats, low, gap)] if repeats else []
        if remaining:
            candidates = list(column_patterns(splits, high, gap, remaining))
            rest = min(
                candidates,
                key=lambda pattern: (capacity(pattern), extent(pattern, gap), preference(pattern)),
                default=full,
            )
            if max_fill:
                rest = fullest(splits, extent(rest, gap), gap)
            if max_fill and len(orientations) > 1:
                short = min(candidates, key=lambda x: (extent(x, gap), capacity(x), preference(x)), default=rest)
                short = fullest(splits, extent(short, gap), gap)
                if extent(short, gap) < extent(rest, gap) and capacity(short) < per_block:
                    compact = block(short, 1, low, gap)
            if repeats and capacity(rest) == per_block:
                patterns[0]["repeats"] += 1
            else:
                patterns.append(block(rest, 1, low, gap))
    produced = sum(part["count"] * part["repeats"] for part in patterns)
    if not max_block and low < high and quantity > per_block and quantity % per_block:
        choice = repeat_fit(splits, low, high, orientations, gap, quantity, produced)
        if choice is not None:
            _, pattern, repeats = choice
            per_block = capacity(pattern)
            patterns = [block(pattern, repeats, low, gap)]
            produced = per_block * repeats
            compact = None
    return {
        "roll_mm": mm(roll),
        "working_width_mm": mm(width),
        "capacity": per_block,
        "compact": compact,
        "status": "рассчитано",
        "blocks": patterns,
        "produced": produced,
        "extra": produced - quantity if quantity else None,
    }


def calculate(config):
    width = units(config["sticker_width_mm"], "sticker_width_mm")
    height = units(config["sticker_height_mm"], "sticker_height_mm")
    low = units(config["block_min_mm"], "block_min_mm")
    high = units(config["block_max_mm"], "block_max_mm")
    gap = units(config["gap_mm"], "gap_mm", positive=False, signed=True)
    marks = units(config.get("margin_mm", 50), "margin_mm", positive=False)
    if gap <= -min(width, height):
        raise ValueError("Перекрытие должно быть меньше короткой стороны наклейки.")
    if low > high:
        raise ValueError("Минимальная высота больше максимальной.")
    rotation = config["rotate_90"]
    if type(rotation) is not bool:
        raise ValueError("Поле rotate_90 должно быть true или false.")
    mode = config.get("mode", "quantity")
    if mode not in ("quantity", "max_block"):
        raise ValueError("Режим должен быть quantity или max_block.")
    quantity = config.get("quantity")
    if quantity is None and mode == "quantity":
        raise ValueError("Для раскладки по тиражу нужно указать количество.")
    if quantity is not None and (type(quantity) is not int or quantity < 1):
        raise ValueError("Тираж должен быть положительным целым числом.")
    orientations = [(width, height, 0)]
    if rotation and width != height:
        orientations.append((height, width, 90))
    widths = config["roll_widths_mm"]
    if not isinstance(widths, list) or not widths:
        raise ValueError("Нужно выбрать хотя бы одну ширину рулона.")
    rolls = sorted({units(value, "roll_widths_mm") for value in widths})
    return [layout(roll, low, high, orientations, gap, quantity, mode == "max_block", marks, config.get("max_fill", True)) for roll in rolls]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path, help="Путь к JSON с параметрами раскладки.")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    started = time.perf_counter()
    try:
        config = json.loads(args.input.read_text(encoding="utf-8-sig"))
        alternatives = []
        if "designs" in config:
            results = []
            for gap in [config["gap_mm"], *config.get("other_gaps", [])]:
                batch = [dict(roll, design=index)
                         for index, design in enumerate(config["designs"])
                         for roll in calculate({**config, **design, "gap_mm": gap})]
                if gap == config["gap_mm"]:
                    results = batch
                else:
                    alternatives.append({"gap": gap, "rolls": batch})
        else:
            results = calculate(config)
    except (OSError, InvalidOperation, KeyError, TypeError, ValueError) as error:
        parser.exit(2, f"Ошибка параметров раскладки: {error}\n")
    duration_ms = round((time.perf_counter() - started) * 1000, 2)
    print(json.dumps({"duration_ms": duration_ms, "rolls": results, "alternatives": alternatives}, ensure_ascii=False))


if __name__ == "__main__":
    main()
