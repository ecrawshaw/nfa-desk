"""Turn the desktop app's stop file into Ctrl-C. Python 3.9-compatible."""
import _thread
import os
import queue
import threading
import time

INTERVAL = 0.25
_interrupted = threading.Event()


def start(path):
    def watch():
        while not os.path.exists(path):
            time.sleep(INTERVAL)
        _thread.interrupt_main()
        _interrupted.set()

    threading.Thread(target=watch, name="NFA Desk stop file", daemon=True).start()


def read_queue(messages, timeout=None):
    """Use bounded waits so CPython can deliver a pending interrupt on every OS."""
    deadline = None if timeout is None else time.monotonic() + timeout
    while True:
        if _interrupted.is_set():
            raise KeyboardInterrupt
        wait = INTERVAL if deadline is None else min(INTERVAL, max(0, deadline - time.monotonic()))
        try:
            return messages.get(timeout=wait)
        except queue.Empty:
            if deadline is not None and time.monotonic() >= deadline:
                raise


def stdin_lines(stream):
    """Read without holding sys.stdin's buffered lock during interpreter shutdown."""
    fd, encoding = stream.fileno(), stream.encoding or "utf-8"
    pending = b""
    while True:
        chunk = os.read(fd, 4096)
        if not chunk:
            if pending:
                yield pending.decode(encoding)
            return
        *lines, pending = (pending + chunk).split(b"\n")
        for line in lines:
            yield (line + b"\n").decode(encoding)


class Input:
    """Move blocking stdin reads off the main thread while preserving EOF."""

    def __init__(self, stream):
        self.messages = queue.Queue()
        self.eof = False

        def read():
            try:
                for line in stdin_lines(stream):
                    self.messages.put(line)
            finally:
                self.messages.put("")

        threading.Thread(target=read, name="NFA Desk stdin", daemon=True).start()

    def readline(self):
        if self.eof:
            return ""
        line = read_queue(self.messages)
        self.eof = not line
        return line
