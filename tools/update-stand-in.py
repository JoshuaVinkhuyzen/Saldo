"""
A stand-in for GitHub's "latest release" answer, for trying Saldo's check for updates without a
real release (the notice, Help's "Check for updates", the switch). Not part of Saldo.

    python tools/update-stand-in.py --tag v0.9.0            # a newer version than any Saldo so far
    python tools/update-stand-in.py --tag v0.5.0            # up to date, when this build is 0.5.0
    python tools/update-stand-in.py --status 404            # "no release published yet"
    python tools/update-stand-in.py --body "not json"       # an answer that is not a release

Then start Saldo with the address in SALDO_UPDATE_URL (set it only for that run):

    set SALDO_UPDATE_URL=http://localhost:5900/latest

"No connection" needs no server: point SALDO_UPDATE_URL at a port nothing listens on.
On the Android emulator, `adb reverse tcp:5900 tcp:5900` makes the host's port its own localhost,
and the build has to allow cleartext traffic (a throwaway change; Saldo itself only ever asks https).

Every request is printed with its headers, which is how to see what Saldo sends: a User-Agent of
"Saldo/<version>", an Accept, and nothing else of its own.
"""
import argparse
import json
from http.server import BaseHTTPRequestHandler, HTTPServer

parser = argparse.ArgumentParser()
parser.add_argument("--port", type=int, default=5900)
parser.add_argument("--tag", default="v0.9.0")
parser.add_argument("--status", type=int, default=200)
parser.add_argument("--body", default=None, help="send this text as it is, instead of a release")
parser.add_argument("--delay", type=float, default=0, help="seconds to wait before answering (to try the timeout)")
args = parser.parse_args()


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        print(f"GET {self.path}")
        for name, value in self.headers.items():
            print(f"    {name}: {value}")
        if args.delay:
            import time
            time.sleep(args.delay)

        if self.path.startswith("/release"):
            page = f"<h1>Saldo {args.tag}: the release page (stand-in)</h1>".encode()
            self.send_response(200)
            self.send_header("Content-Type", "text/html")
            self.send_header("Content-Length", str(len(page)))
            self.end_headers()
            self.wfile.write(page)
            return

        host = self.headers.get("Host", f"localhost:{args.port}")
        body = (args.body if args.body is not None else json.dumps({
            "tag_name": args.tag,
            "name": f"Saldo {args.tag.lstrip('v')}",
            "html_url": f"http://{host}/release/{args.tag}",
            "draft": False,
            "prerelease": False,
        })).encode()
        self.send_response(args.status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *_):
        pass


print(f"Answering on http://localhost:{args.port}/latest with {args.tag} (status {args.status}). Ctrl+C to stop.", flush=True)
HTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
