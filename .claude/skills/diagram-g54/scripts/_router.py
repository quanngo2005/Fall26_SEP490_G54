"""Grid router shared by render_class.py: A* on a 0.05 inch grid, bends and overlaps cost extra, boxes are obstacles."""
import heapq

G = 0.05  # routing grid, inches


def _cell(v):
    return int(round(v / G))


class _Router:
    def __init__(self, boxes):
        xs = [b[0] for b in boxes.values()] + [b[2] for b in boxes.values()]
        ys = [b[1] for b in boxes.values()] + [b[3] for b in boxes.values()]
        self.x0, self.y0 = _cell(min(xs)) - 14, _cell(min(ys)) - 14
        self.x1, self.y1 = _cell(max(xs)) + 14, _cell(max(ys)) + 14
        self.blocked = {}
        for name, (l, t, r, b) in boxes.items():
            for cx in range(_cell(l) - 2, _cell(r) + 3):
                for cy in range(_cell(t) - 2, _cell(b) + 3):
                    self.blocked.setdefault((cx, cy), set()).add(name)
        self.h_used, self.v_used = set(), set()
        self.overlaps = 0

    def route(self, start, end, first_dir, own):
        """A* from start cell to end cell; state = (x, y, dir); dirs 0 right, 1 down, 2 left, 3 up."""
        moves = [(1, 0), (0, 1), (-1, 0), (0, -1)]
        h = lambda x, y: abs(x - end[0]) + abs(y - end[1])
        open_ = [(h(*start), 0, start[0], start[1], first_dir)]
        best, prev = {(start[0], start[1], first_dir): 0}, {}
        while open_:
            _, cost, x, y, d = heapq.heappop(open_)
            if (x, y) == end:
                path, key = [(x, y)], (x, y, d)
                while key in prev:
                    key = prev[key]
                    path.append((key[0], key[1]))
                return path[::-1]
            if cost > best.get((x, y, d), 1e9):
                continue
            for nd, (dx, dy) in enumerate(moves):
                if (nd + 2) % 4 == d:
                    continue
                nx, ny = x + dx, y + dy
                if not (self.x0 <= nx <= self.x1 and self.y0 <= ny <= self.y1):
                    continue
                if (nx, ny) in self.blocked:
                    continue
                step = 1 + (5 if nd != d else 0)
                horiz = nd % 2 == 0
                same, cross = (self.h_used, self.v_used) if horiz else (self.v_used, self.h_used)
                if (nx, ny) in same:
                    step += 30
                elif any((nx + ox, ny + oy) in same for ox, oy in ((0, 1), (0, -1)) if horiz) or                         any((nx + ox, ny + oy) in same for ox, oy in ((1, 0), (-1, 0)) if not horiz):
                    step += 4
                elif (nx, ny) in cross:
                    step += 2
                nc = cost + step
                key = (nx, ny, nd)
                if nc < best.get(key, 1e9):
                    best[key] = nc
                    prev[key] = (x, y, d)
                    heapq.heappush(open_, (nc + h(nx, ny), nc, nx, ny, nd))
        return None

    def mark(self, path):
        for (ax, ay), (bx, by) in zip(path, path[1:]):
            used = self.h_used if ay == by else self.v_used
            cells = {(x, y) for x in range(min(ax, bx), max(ax, bx) + 1) for y in range(min(ay, by), max(ay, by) + 1)}
            self.overlaps += len(cells & used)
            used.update(cells)


def _simplify(pts):
    out = [pts[0]]
    for p, nxt in zip(pts[1:], pts[2:] + [None]):
        if nxt is not None and ((out[-1][0] == p[0] == nxt[0]) or (out[-1][1] == p[1] == nxt[1])):
            continue
        out.append(p)
    return out
