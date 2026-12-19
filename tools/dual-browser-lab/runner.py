"""Local-only isolated Chromium peer diagnostics."""
import asyncio
import json
import secrets
import threading
from collections import deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from time import monotonic

ROOT = Path(__file__).parent
PEERS = ("host", "guest")
BACKEND_ID = "3f-dual-lab/playwright-chromium/v1"
RUNTIME_KIND = "playwright-chromium"
PAGE = """<!doctype html><canvas width="480" height="240"></canvas><script>
let frame=0, position=0, remote=0;
const ctx=document.querySelector('canvas').getContext('2d');
window.step=()=>++position;
window.receive=n=>{remote=n};
window.addEventListener('error',()=>window.report('js_error',1));
window.addEventListener('unhandledrejection',()=>window.report('js_error',1));
function draw(){frame++;ctx.clearRect(0,0,480,240);
ctx.fillRect(position%450,60,20,20);ctx.fillRect(remote%450,120,20,20);
if(frame%30===0)window.report('frame',frame);requestAnimationFrame(draw)}
requestAnimationFrame(draw);
</script>"""


class Lab:
    def __init__(self):
        self.lock = threading.Lock()
        self.events = deque(maxlen=1000)
        self.running = False
        self.error = None
        self.stop_event = threading.Event()
        self.started = 0

    def record(self, peer, kind, value=0):
        if (peer not in PEERS or kind not in ("start", "stop", "send", "receive", "frame", "js_error")
                or type(value) is not int or not 0 <= value <= 2**53 - 1):
            raise ValueError("Invalid diagnostic event")
        with self.lock:
            self.events.append(dict(ms=round((monotonic()-self.started)*1000),
                                    peer=peer, kind=kind, value=value))

    def snapshot(self):
        with self.lock:
            return dict(backend=BACKEND_ID, runtime=RUNTIME_KIND, running=self.running,
                        error=self.error, events=list(self.events))

    def start(self):
        with self.lock:
            if self.running:
                return False
            self.events.clear()
            self.error = None
            self.started = monotonic()
            self.stop_event.clear()
            self.running = True
            threading.Thread(target=self.run, daemon=True).start()
            return True

    def stop(self):
        self.stop_event.set()

    def run(self):
        try:
            asyncio.run(self.exercise())
        except Exception as exc:
            with self.lock:
                self.error = type(exc).__name__
        finally:
            with self.lock:
                self.running = False

    async def exercise(self):
        from playwright.async_api import async_playwright
        browsers = []
        async with async_playwright() as pw:
            try:
                pages = []
                for peer in PEERS:
                    browser = await pw.chromium.launch(headless=True, timeout=15000)
                    browsers.append(browser)
                    context = await browser.new_context()
                    await context.route("**/*", lambda route: route.abort())
                    page = await context.new_page()
                    await page.expose_function("report", lambda kind, value, p=peer: self.record(p, kind, value))
                    await page.set_content(PAGE, timeout=10000)
                    pages.append(page)
                    self.record(peer, "start")
                for _ in range(80):
                    if self.stop_event.is_set():
                        break
                    values = await asyncio.gather(*(p.evaluate("step()") for p in pages))
                    for peer, value in zip(PEERS, values):
                        self.record(peer, "send", value)
                    await asyncio.gather(*(p.evaluate("n=>receive(n)", values[1-i])
                                           for i, p in enumerate(pages)))
                    for i, peer in enumerate(PEERS):
                        self.record(peer, "receive", values[1-i])
                    await asyncio.sleep(0.1)
            finally:
                for browser in reversed(browsers):
                    await browser.close()
                for peer in PEERS:
                    self.record(peer, "stop")


def serve():
    lab = Lab()
    token = secrets.token_urlsafe(32)

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def reply(self, status, body, content_type):
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(body)

        def valid_host(self):
            return self.headers.get("Host") == f"127.0.0.1:{self.server.server_port}"

        def do_GET(self):
            if not self.valid_host():
                return self.reply(403, b"", "text/plain")
            if self.path == "/":
                body = (ROOT / "index.html").read_text(encoding="utf-8").replace("__TOKEN__", token)
                return self.reply(200, body.encode(), "text/html; charset=utf-8")
            if self.path == "/status":
                return self.reply(200, json.dumps(lab.snapshot()).encode(), "application/json")
            self.reply(404, b"", "text/plain")

        def do_POST(self):
            if not self.valid_host() or self.headers.get("X-Lab-Token") != token:
                return self.reply(403, b"", "text/plain")
            if self.path == "/start":
                lab.start()
            elif self.path == "/stop":
                lab.stop()
            else:
                return self.reply(404, b"", "text/plain")
            self.reply(200, b"{}", "application/json")

    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    print(f"Open http://127.0.0.1:{server.server_port}/", flush=True)
    try:
        server.serve_forever()
    finally:
        lab.stop()
        server.server_close()


if __name__ == "__main__":
    serve()
