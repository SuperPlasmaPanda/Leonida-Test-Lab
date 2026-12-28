"""What was read out of a big file, kept beside it: normal play's side is the same for every run, and reading it took most of the time.

It is made anew when one of the files, or one of the programs here, is another (size and time)."""
import os, pickle

HERE = os.path.dirname(os.path.abspath(__file__))


def stamp(paths):
    code = [os.path.join(HERE, f) for f in sorted(os.listdir(HERE)) if f.endswith(".py")]
    return [(os.path.basename(p), os.stat(p).st_size, os.stat(p).st_mtime_ns) for p in [*paths, *code]]


def kept(beside, name, make, *others):
    """make(), or what it gave the last time for these files; `beside`: the file it is kept beside, as <file>.<name>.kept"""
    is_now, path = stamp([beside, *others]), f"{beside}.{name}.kept"
    try:
        with open(path, "rb") as f:
            if pickle.load(f) == is_now:
                return pickle.load(f)
    except (OSError, EOFError, pickle.UnpicklingError, AttributeError, ImportError, IndexError):
        pass
    out, part = make(), f"{path}.{os.getpid()}.part"
    try:
        with open(part, "wb") as f:
            pickle.dump(is_now, f, -1)
            pickle.dump(out, f, -1)
        os.replace(part, path)
    except OSError:   # (no room, or somebody has it open: it is read again the next time)
        if os.path.exists(part):
            os.remove(part)
    return out
