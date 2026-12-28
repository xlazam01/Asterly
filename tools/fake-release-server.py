"""A fake GitHub release API for an end-to-end updater check (#447, docs/releasing.md). Loopback only, no real GitHub call.

    python tools/fake-release-server.py <zip> [--port 8765] [--bad-checksum]

Answers /repos/xlazam01/Asterly/releases/latest with one release, tagged v<version> from the zip's name, whose assets are the zip and
its .sha256 (read from beside the zip; --bad-checksum serves a wrong one), and serves both under /dl/. Point Asterly at it with
ASTERLY_UPDATE_API=http://127.0.0.1:<port>/ . Stops on Ctrl+C.
"""
import argparse
import json
import pathlib
import re
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("zip")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--bad-checksum", action="store_true")
    args = parser.parse_args()

    zip_path = pathlib.Path(args.zip).resolve()
    match = re.fullmatch(r"Asterly-(.+)-win-x64\.zip", zip_path.name)
    if not match:
        sys.exit("the zip must be named Asterly-<version>-win-x64.zip")
    version = match.group(1)
    checksum = zip_path.with_name(zip_path.name + ".sha256").read_bytes()
    if args.bad_checksum:
        checksum = ("0" * 64 + "  " + zip_path.name + "\n").encode("ascii")
    base = f"http://127.0.0.1:{args.port}/"
    release = json.dumps({
        "tag_name": "v" + version,
        "draft": False,
        "prerelease": False,
        "published_at": "2026-11-21T12:00:00Z",
        "html_url": f"https://github.com/xlazam01/Asterly/releases/tag/v{version}",
        "body": f"- Local test release {version}\n- Served by tools/fake-release-server.py",
        "assets": [
            {"name": zip_path.name, "browser_download_url": base + "dl/" + zip_path.name},
            {"name": zip_path.name + ".sha256", "browser_download_url": base + "dl/" + zip_path.name + ".sha256"},
        ],
    }).encode("utf-8")

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            path = self.path.split("?")[0]
            print(f"GET {self.path}  User-Agent: {self.headers.get('User-Agent')}", flush=True)
            if path == "/repos/xlazam01/Asterly/releases/latest":
                self.answer(release, "application/json")
            elif path == "/dl/" + zip_path.name:
                self.answer(zip_path.read_bytes(), "application/zip")
            elif path == "/dl/" + zip_path.name + ".sha256":
                self.answer(checksum, "text/plain")
            else:
                self.send_error(404)

        def answer(self, body, kind):
            self.send_response(200)
            self.send_header("Content-Type", kind)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *args):
            pass

    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    print(f"serving Asterly {version} at {base}" + (" with a wrong checksum" if args.bad_checksum else ""), flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
