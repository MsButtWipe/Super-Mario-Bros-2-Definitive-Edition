"""Finds a way through every level for the computer racers, from what Dump.cs wrote down.

python -X utf8 routes.py areas.json ../../godot/levels/routes.json

A route is a list of areas with [x, y, seconds, how, ..] for each point on the way. x and y are the player's as the
game counts them. How: 0 walking, -1 climbing, -2 up or -3 down a shaft, -4 through a door, -5 waiting,
-6 carried by something, -7 falling, and above that the height of a jump in pixels. Only these numbers go into the game, and nothing out of the ROM.
"""
import collections, heapq, json, math, multiprocessing, sys

RUN, CLIMB, G = 8.0, 5.0, 26.0
DOORS = {0x50, 0x51, 0x52, 0x83}
CLIMBS = {0xC2, 0xD4, 0xC3, 0xC4, 0x07, 0x80, 0x81, 0x94, 0x95, 0x17}
BLOCKS = set(range(0x69, 0x6E))
LIMIT = [[0x01, 0x43, 0x80, 0xC0], [0x12, 0x60, 0x91, 0xCA], [0x18, 0x69, 0x98, 0xD5]]
HAWKMOUTHS = {0x43, 0x2D}  # 0x42 is where a level begins
BOSSES = {0x1D, 0x1F, 0x2A, 0x21, 0x2C}
BIRDO, KEY = 0x1C, 0x3D


class Area:
    def __init__(s, d):
        s.id, s.wide, s.last = d['area'], bool(d['across']), min(d['last'], 9)
        t = bytes.fromhex(d['tiles'])
        s.pointers = [(a[0], a[1] >> 4, a[1] & 15) for a in (bytes.fromhex(d['pointers'][i * 4:i * 4 + 4]) for i in range(10))]
        s.begin = (d['x'] // 16, d['y'] // 16 + 1)
        s.w, s.n = (16 * (s.last + 1), 15) if s.wide else (16, 15 * (s.last + 1))
        s.g = [[t[(c // 16 if s.wide else r // 15) * 0xF0 + r % 15 * 16 + c % 16] for c in range(s.w)] for r in range(s.n)]
        s.things = []
        e, at = bytes.fromhex(d['enemies']), 0
        for page in range(s.last + 1):
            count = e[at]
            if count == 0 or at + count > 256:
                break
            for i in range(at + 1, at + count - 1, 2):
                kind, xy = e[i] & 0x7F, e[i + 1]
                kind = kind - 0x40 if 0x5C <= kind < 0x7C else kind
                c, r = xy >> 4, xy & 15
                s.things.append((kind, page * 16 + c, r) if s.wide else (kind, c, page * 15 + r))
            at += count

    def tile(s, c, r): return s.g[r][c] if 0 <= r < s.n and 0 <= c < s.w else 0x40
    def kind(s, c, r, k): v = s.tile(c, r); return v >= LIMIT[k][v >> 6]
    def solid(s, c, r):
        if not 0 <= c < s.w: return True
        return s.kind(c, r, 2) and s.tile(c, r) not in BLOCKS and s.tile(c, r) != 0x9D
    def slow(s, c, r): return s.tile(c, r) in BLOCKS or s.tile(c, r) in (0x9D, 0x93)
    def floor(s, c, r): return 0 <= r < s.n and s.kind(c, r, 1) and s.tile(c, r) != 0x1A
    def free(s, c, r): return 0 <= c < s.w and not s.solid(c, r)
    def stand(s, c, r): return 0 <= r < s.n - 1 and s.free(c, r) and s.floor(c, r + 1)
    def climb(s, c, r): return 0 <= r < s.n and 0 <= c < s.w and s.tile(c, r) in CLIMBS
    def page(s, c, r): return c // 16 if s.wide else r // 15


def arc(l, a, b, high):
    (c0, r0), (c1, r1) = a, b
    rise = r0 - r1
    h = max(high, rise + .3)
    up, down = math.sqrt(h), math.sqrt(h - rise)
    n = max(4, int(abs(c1 - c0) * 2 + h * 2))
    for i in range(1, n):
        t = i / n
        y = h - (t * (up + down) - up) ** 2
        x, r = c0 + (c1 - c0) * t, r0 - y
        for cx in {math.floor(x + .25), math.floor(x + .75)}:
            for ry in {math.floor(r + .4), math.floor(r + .9)}:
                if ry >= 0 and l.solid(cx, ry):
                    return None
    return h


def air(h, rise): return .95 * (math.sqrt(2 * h / G) + math.sqrt(2 * max(0, h - rise) / G))


def steps(l, c, r):
    """Every (cell, seconds, how) that can come after this one."""
    out = []
    grounded = l.stand(c, r)
    if l.climb(c, r):
        for d in (-1, 1):
            if l.climb(c, r + d) or (l.free(c, r + d) and 0 <= r + d < l.n and l.stand(c, r + d)):
                out.append(((c, r + d), 1 / CLIMB, -1))
        for d in (-1, 1):
            if l.climb(c + d, r) or l.stand(c + d, r):
                out.append(((c + d, r), 1 / CLIMB, -1))
    if grounded:
        if l.climb(c, r + 1): out.append(((c, r + 1), 1 / CLIMB, -1))
        if l.tile(c, r + 1) in (0x93, 0x9D) or l.tile(c, r + 1) in BLOCKS: out.append(((c, r + 1), .4 if l.tile(c, r + 1) == 0x93 else 1.2, -3))
        for d in (-1, 1):
            b = (c + d, r)
            if l.stand(*b) or l.climb(*b):
                out.append((b, 1 / RUN * (1 if l.free(b[0], r - 1) else 1.7) + (.4 if l.slow(*b) else 0), 0))
    # Someone inside of what was dug out falls on.
    if not grounded and not l.climb(c, r):
        q = r
        while q < l.n - 1 and not l.stand(c, q) and l.free(c, q + 1): q += 1
        if q != r and l.stand(c, q): out.append(((c, q), math.sqrt(2 * (q - r) / G) + .02, -3))
        if l.tile(c, r + 1) in (0x93,): out.append(((c, r + 1), .4, -3))
        for d in (-1, 1):
            if l.free(c + d, r): out.append(((c + d, r), 1.5 / RUN + (.4 if l.slow(c + d, r) else 0), 0))
    if not l.wide:
        # A long way down, around whatever is in it
        for d in (-1, 0, 1):
            if l.free(c + d, r + 1) and l.free(c + d, r) and r + 1 < l.n and (d or not grounded): out.append(((c + d, r + 1), .08 if d == 0 else .14, -7))
    for dc in range(-14, 15) if grounded else range(-4, 5):
        for r2 in range(max(0, r - 8), min(l.n, r + 34)):
            b = (c + dc, r2)
            if (dc == 0 and r2 == r) or (abs(dc) == 1 and r2 == r) or not (0 <= b[0] < l.w): continue
            if not l.stand(*b) and not (l.climb(*b) and abs(dc) < 6 and abs(r2 - r) < 6): continue
            if dc == 0 and (r2 > r): continue
            rise, far, cheat = r - r2, abs(dc), 0
            if rise > 5 or far > (8 if rise <= 2 else 6): cheat = 2.5 + max(0, rise - 5) * .8 + max(0, far - 8) * .35
            low = .4 if rise < 0 and far <= 2 else min(4.8, max(1.2, far * .45))
            h = arc(l, (c, r), b, low)
            if h is None and rise < 5: h = arc(l, (c, r), b, 4.8)
            if h is None and cheat: h = arc(l, (c, r), b, max(rise, 0) + 4.5)
            if h is None:
                if 0 < far <= 6 and -34 <= rise <= 5 and rise != 0:
                    way = 1 if dc > 0 else -1
                    for m in range(c, b[0] + way, way):
                        if all(not l.solid(k, r) for k in range(c, m + way, way)) and all(not l.solid(m, q) for q in range(min(r, r2), max(r, r2) + 1)) and all(not l.solid(k, r2) for k in range(m, b[0] + way, way)):
                            out.append((b, far / RUN + (air(rise + .3, rise) + cheat if rise > 0 else math.sqrt(-2 * rise / G)) + .3, ('shaft', m)))
                            break
                continue
            out.append((b, max(far / RUN, air(h, rise)) + .1 + cheat, round(h * 16)))
    if grounded and not (l.stand(c - 1, r) and l.stand(c + 1, r)): out += ride(l, c, r)
    return out


def ride(l, c, r):
    """What a carpet, a bird, a log or a whale takes someone across, where jumping isn't enough."""
    out = []
    for r2 in range(max(0, r - (6 if l.wide else 70)), min(l.n, r + (7 if l.wide else 20))):
        for c2 in range(max(0, c - 6), min(l.w, c + (70 if l.wide else 16))):
            far, high = abs(c2 - c), abs(r2 - r)
            if max(far, high) < 6 or not (l.stand(c2, r2) or l.climb(c2, r2)): continue
            way = 1 if c2 >= c else -1
            # Up first, then over, and down onto it. Or low, where there is little room.
            for top, tall in ((max(0, min(r, r2) - 1), 1), (max(r, r2), 0)):
                if all(not l.solid(c, q) for q in range(min(top, r), max(top, r) + 1)) and all(not l.solid(c2, q) for q in range(min(top, r2), max(top, r2) + 1)) \
                        and all(not l.solid(k, q) for k in range(c, c2 + way, way) for q in range(max(0, top - tall), top + 1)):
                    out.append(((c2, r2), 3 + (far + abs(r - top) + abs(r2 - top)) / 6.5, ('ride', top)))
                    break
    return out


def arrive(areas, to, page, way, c, r):
    """Where someone comes out, as the game looks for it."""
    l = areas[to]
    page = min(page, l.last)
    col = 15 - c % 16
    base = (page * 16, 0) if l.wide else (0, page * 15)
    if way == 'door':
        for only in (True, False):
            for q in range(14, -1, -1):
                for k in ([col] if only else range(16)):
                    if l.tile(base[0] + k, base[1] + q) in DOORS: return base[0] + k, base[1] + q
    if way == 'vine':
        rows = range(14, -1, -1) if r % 15 < 7 else range(15)
        for only in (True, False):
            for q in rows:
                for k in ([col] if only else range(16)):
                    if l.climb(base[0] + k, base[1] + q): return base[0] + k, base[1] + q
    for k in (7, 8, 6, 9, 5, 10, 4, 11, 3, 12):
        for q in range(15 if l.wide else 45):
            if l.stand(base[0] + k, base[1] + q): return base[0] + k, base[1] + q
    return base[0] + 7, base[1] + 7


def way_through(areas, level):
    everything = [(a.id, t) for a in areas.values() for t in a.things]
    keys = {(i, t[1] + d, t[2] + e) for i, t in everything if t[0] == KEY for d in (-1, 0, 1) for e in range(-1, 3)}
    first = areas[0]
    start = (0, *(first.begin if first.free(*first.begin) else arrive(areas, 0, 0, 'start', 7, 0)), 0)
    dist, prev, done, queue = {start: 0.0}, {}, set(), [(0.0, 0, start)]
    memo = {}
    while queue:
        t, _, s = heapq.heappop(queue)
        if s in done: continue
        done.add(s)
        if s == 'end': break
        i, c, r, key = s
        l = areas[i]
        if (i, c, r) in keys and not key: key = 1
        if (i, c, r) not in memo: memo[i, c, r] = steps(l, c, r)
        out = [((i, *b, key), k, how) for b, k, how in memo[i, c, r]]
        page = l.page(c, r)
        to = l.pointers[page] if page < 10 else (0, 0, 0)
        inside = to[0] == level and to[1] in areas and to[1:] != (0, 0)
        tile = l.tile(c, r)
        if tile == 0x56: out.append(('end', .3, -4))
        if tile in DOORS and inside:
            wait = 0 if tile != 0x50 or key else 14
            out.append(((to[1], *arrive(areas, to[1], to[2], 'door', c, r), 0 if tile == 0x50 else key), 1.4 + wait, -4))
        if inside and l.climb(c, r) and (r == 0 or r == l.n - 1):
            out.append(((to[1], *arrive(areas, to[1], to[2], 'vine', c, r), key), .5, -4))
        if inside and l.tile(c, r + 1) == 0x6F:
            out.append(((to[1], *arrive(areas, to[1], to[2], 'jar', c, r), key), 1.4, -4))
        if inside and tile == 0x46:
            out.append(((to[1], *arrive(areas, to[1], to[2], 'rocket', c, r), key), 4, -4))
        for kind, x, y in l.things:
            if kind in HAWKMOUTHS and abs(x - c) <= 1 and 0 <= r - y <= 4 and l.stand(c, r):
                fight = 5 if any(o[0] == BIRDO and l.page(o[1], o[2]) == page for o in l.things) else 1
                fight = 7 if kind == 0x2D else fight
                if to[0] == level + 1 or not inside: out.append(('end', fight, -5))
                else: out.append(((to[1], *arrive(areas, to[1], to[2], 'door', c, r), key), fight + 1, -4))
            if kind in BOSSES and 2 <= abs(x - c) <= 5 and l.stand(c, r) and l.page(c, r) == l.page(x, y): out.append(('end', 12, -5))
        for b, k, how in out:
            if t + k < dist.get(b, 1e9):
                dist[b] = t + k
                prev[b] = (s, how, k)
                heapq.heappush(queue, (t + k, len(prev) * 1000 + len(queue), b))
    if 'end' not in prev: return None, {s[0] for s in done if s != 'end'}
    trail, s = [], 'end'
    while s != start:
        p, how, k = prev[s]
        trail.append((p, s, how, k))
        s = p
    return trail[::-1], start


def written(trail, start):
    at = lambda s: (s[1] * 16, (s[2] - 1) * 16)
    parts = [[start[0], [[*at(start), 0, 0]]]]
    cheats = rides = 0
    for a, b, how, k in trail:
        points = parts[-1][1]
        if b == 'end' or b[0] != a[0] or how == -4:
            wait = k - 1.4 if how == -4 else k
            if wait > .5: points.append([*at(a), round(wait, 2), -5])
            if b != 'end':
                parts.append([b[0], [[*at(b), 0, 0], [*at(b), .5, -4]]])
            continue
        x, y = at(b)
        if isinstance(how, tuple) and how[0] == 'ride':
            rides += 1
            ax, ay = at(a)
            top = (how[1] - 1) * 16
            for px, py in ((ax, top), (x, top), (x, y)):
                far = math.dist(points[-1][:2], (px, py)) / 16
                if far: points.append([px, py, far / 6.5, -6])
            continue
        if isinstance(how, tuple):
            ax, ay = at(a)
            mx, fall = how[1] * 16, abs(b[2] - a[2])
            up = b[2] < a[2]
            if mx != ax: points.append([mx, ay, abs(mx - ax) / 16 / RUN, 0])
            points.append([mx, y, air(fall + .3, fall) if up else math.sqrt(2 * fall / G) + .05, -2 if up else -3])
            if x != mx: points.append([x, y, abs(mx - x) / 16 / RUN, 0])
            continue
        if how > 0 and (abs(b[1] - a[1]) > 8 or a[2] - b[2] > 5): cheats += 1
        last = points[-1]
        same = len(points) > 1 and last[3] == how and how in (0, -1, -7)
        if same and ((x - last[0], y - last[1]) == (0, 0) or math.atan2(y - last[1], x - last[0]) == math.atan2(last[1] - points[-2][1], last[0] - points[-2][0])):
            last[0], last[1], last[2] = x, y, last[2] + k
        else:
            points.append([x, y, k, how])
    return [[i, [v for p in points for v in (p[0], p[1], round(p[2], 2), p[3])]] for i, points in parts], (cheats, rides)


def work(job):
    level, areas = job
    trail, start = way_through({a['area']: Area(a) for a in areas}, level)
    if trail is None: return level, None, start
    return level, *written(trail, start)


if __name__ == '__main__':
    levels = collections.defaultdict(list)
    for a in json.load(open(sys.argv[1])): levels[a['level']].append(a)
    routes = {}
    with multiprocessing.Pool(6) as pool:
        for level, route, more in pool.imap(work, sorted(levels.items())):
            if route is None:
                print(level, 'NO WAY, only', sorted(more))
                continue
            routes[level] = route
            print(level, 'areas', [p[0] for p in route], round(sum(sum(p[1][2::4]) for p in route)), 'seconds', more, 'long jumps and rides')
    with open(sys.argv[2], 'w', newline='\n') as f:
        json.dump([routes.get(i, []) for i in range(20)], f, separators=(',', ':'))
