"""stamp.py <raw log> <stamped log>: copies stdin to the raw log and, with milliseconds since start, to the stamped log."""
import sys, time
t0 = time.monotonic()
with open(sys.argv[1], "w", buffering=1, errors="replace") as raw, open(sys.argv[2], "w", buffering=1, errors="replace") as ts:
    for line in sys.stdin:
        raw.write(line)
        ts.write(f"{int((time.monotonic() - t0) * 1000):>8} {line}")
