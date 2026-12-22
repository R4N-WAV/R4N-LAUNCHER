#!/usr/bin/env python3
"""A producer's launcher profile for upgrade tests: made-up data only.

  profile.py seed   DATA SNAPSHOT [--rows N]   fills prompts.db and settings.json the way 1.x wrote them
  profile.py verify DATA SNAPSHOT              every prompt byte, id, order and time, and every setting, must be as seeded
  profile.py settle DATA SNAPSHOT              the same after the shipped version ran, which fits its window size to the
                                               screen when it closes: that size is taken over into the snapshot"""
import datetime, json, pathlib, sqlite3, sys

DAY = datetime.timedelta(days=1)


def stamp(t): return t.strftime("%Y-%m-%dT%H:%M:%S.%f") + "0Z"


def rows(n):
    now = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=123000)
    yield ("s-tamil", "\u0ba4\u0bae\u0bbf\u0bb4\u0bcd \u0b95\u0bc1\u0bb1\u0bbf\u0baa\u0bcd\u0baa\u0bc1", "\u0bb5\u0ba3\u0b95\u0bcd\u0b95\u0bae\u0bcd\r\n\r\n  \u0b85\u0b9f\u0bc1\u0ba4\u0bcd\u0ba4 \u0bb5\u0bb0\u0bbf  \r\n", 1, now - 9 * DAY, now - 3 * DAY, None)
    yield ("s-emoji", "\U0001F3B9 keys \U0001F469\u200D\U0001F3A4", "\U0001F941\U0001F525 cafe\u0301 vs caf\u00e9\n\n\n\ttab\n", 1, now - 8 * DAY, now - 3 * DAY, None)
    yield ("s-crlf", "Line endings", "one\r\ntwo\nthree\rfour\r\n\r\n   \r\n", 0, now - 7 * DAY, now - 2 * DAY, None)
    yield ("s-blank", "", "\n\n", 0, now - 6 * DAY, now - 2 * DAY, None)
    yield ("s-deleted", "In the bin", "still here for Undo\r\n", 0, now - 5 * DAY, now - 2 * DAY, now - datetime.timedelta(hours=1))
    for i in range(n):
        yield (f"n-{i:04}", f"Synthetic prompt {i}", f"Dark pad in key {i % 12}, take {i}.\r\n" * (1 + i % 5), int(i % 50 == 0), now - 40 * DAY, now - 30 * DAY + datetime.timedelta(minutes=i // 2), None)


def read(data):
    db = sqlite3.connect(f"file:{pathlib.Path(data, 'prompts.db').as_posix()}?mode=ro", uri=True)
    out = db.execute("SELECT id, title, body, pinned, createdUtc, editedUtc, deletedUtc FROM prompts ORDER BY deletedUtc IS NOT NULL, pinned DESC, editedUtc DESC, id").fetchall()
    ok = db.execute("PRAGMA integrity_check").fetchone()[0]
    v = db.execute("PRAGMA user_version").fetchone()[0]
    db.close()
    if ok != "ok" or v != 1: sys.exit(f"prompts.db: integrity {ok}, schema {v}")
    return [list(r) for r in out]


def settings(data): return json.loads(pathlib.Path(data, "settings.json").read_text(encoding="utf-8-sig"))


def main():
    what, data, snap = sys.argv[1:4]
    if what == "seed":
        n = int(sys.argv[5]) if len(sys.argv) > 5 else 495
        db = sqlite3.connect(pathlib.Path(data, "prompts.db"))
        with db:
            for r in rows(n):
                db.execute("INSERT INTO prompts (id, title, body, pinned, createdUtc, editedUtc, deletedUtc) VALUES (?,?,?,?,?,?,?)",
                           (*r[:4], stamp(r[4]), stamp(r[5]), stamp(r[6]) if r[6] else None))
        db.execute("PRAGMA wal_checkpoint(TRUNCATE)")
        db.close()
        s = settings(data)
        s |= {"customVst3Folders": ["C:\\VST3-extra", "D:\\\u0b87\u0b9a\u0bc8\\VST3"], "windowWidth": 1912.0, "windowHeight": 1040.0, "futureField": "kept"}
        pathlib.Path(data, "settings.json").write_text(json.dumps(s, indent=1, ensure_ascii=False), encoding="utf-8")
        pathlib.Path(snap).write_text(json.dumps({"prompts": read(data), "settings": s}, ensure_ascii=False), encoding="utf-8")
        print(f"seeded {n + 5} prompts")
        return
    want = json.loads(pathlib.Path(snap).read_text(encoding="utf-8"))
    got = read(data)
    if got != want["prompts"]:
        a, b = {r[0]: r for r in want["prompts"]}, {r[0]: r for r in got}
        sys.exit(f"prompts differ: missing {sorted(a.keys() - b.keys())[:5]}, new {sorted(b.keys() - a.keys())[:5]}, changed {[k for k in a if k in b and a[k] != b[k]][:5]}, order {[r[0] for r in got] == [r[0] for r in want['prompts']]}")
    s = settings(data)
    if what == "settle":
        for k in "windowWidth", "windowHeight": want["settings"][k] = s[k]
        pathlib.Path(snap).write_text(json.dumps(want, ensure_ascii=False), encoding="utf-8")
        print(f"the shipped version's window: {s['windowWidth']:.0f}x{s['windowHeight']:.0f}")
    lost = {k: (v, s.get(k)) for k, v in want["settings"].items() if s.get(k) != v}
    if lost: sys.exit(f"settings differ: {lost}")
    print(f"{len(got)} prompts exact (ids, order, bodies, times, pins, bin); settings kept")


if __name__ == "__main__":
    main()
