#!/usr/bin/env python3
"""Local-only web server for the DMS2 Mod text editor.

The browser UI and API are served from 127.0.0.1 only. A random token embedded
in the page is required for writes, so an unrelated website cannot silently
submit edits to the local API.
"""

from __future__ import annotations

import argparse
import errno
import hmac
import http.client
import json
import secrets
import sys
import threading
import traceback
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, Dict, Optional
from urllib.parse import urlsplit

from text_store import (
    DEFAULT_BACKUP_DIR,
    TOOL_DIR,
    EditorError,
    load_workspace,
    save_entry,
)


APP_ID = "dms2-mod-text-editor"
VERSION = "1.0.0"
WEB_DIR = TOOL_DIR / "web"
MAX_BODY_BYTES = 2_000_000
PREFERRED_PORTS = range(8765, 8785)

STATIC_FILES = {
    "/": ("index.html", "text/html; charset=utf-8", True),
    "/app.js": ("app.js", "text/javascript; charset=utf-8", False),
    "/style.css": ("style.css", "text/css; charset=utf-8", False),
    "/favicon.svg": ("favicon.svg", "image/svg+xml", False),
}

SECURITY_HEADERS = {
    "Cache-Control": "no-store",
    "X-Content-Type-Options": "nosniff",
    "X-Frame-Options": "DENY",
    "Referrer-Policy": "no-referrer",
    "Content-Security-Policy": (
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; "
        "img-src 'self' data:; connect-src 'self'; font-src 'self'; "
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'"
    ),
}


class EditorHTTPServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def __init__(
        self,
        address: tuple,
        mod_root: Path,
        token: Optional[str] = None,
        backup_root: Optional[Path] = None,
    ):
        self.mod_root = Path(mod_root).resolve()
        self.token = token or secrets.token_urlsafe(32)
        self.backup_root = (backup_root or DEFAULT_BACKUP_DIR).resolve()
        super().__init__(address, EditorRequestHandler)


class EditorRequestHandler(BaseHTTPRequestHandler):
    server_version = "ModTextEditor/" + VERSION
    sys_version = ""
    protocol_version = "HTTP/1.1"

    @property
    def editor_server(self) -> EditorHTTPServer:
        return self.server  # type: ignore[return-value]

    def log_message(self, _format: str, *_args: Any) -> None:
        # The terminal is kept deliberately quiet; unexpected errors are
        # printed with a traceback by _unexpected_error.
        return

    def _send_bytes(
        self,
        status: int,
        body: bytes,
        content_type: str,
        extra_headers: Optional[Dict[str, str]] = None,
    ) -> None:
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        for key, value in SECURITY_HEADERS.items():
            self.send_header(key, value)
        if extra_headers:
            for key, value in extra_headers.items():
                self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def _send_json(self, status: int, payload: Dict[str, Any]) -> None:
        body = json.dumps(payload, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        self._send_bytes(status, body, "application/json; charset=utf-8")

    def _send_error_json(self, status: int, message: str, code: str) -> None:
        self._send_json(status, {"error": message, "code": code})

    def _host_is_allowed(self) -> bool:
        host = (self.headers.get("Host") or "").strip().lower()
        port = self.editor_server.server_address[1]
        allowed = {
            "127.0.0.1:%d" % port,
            "localhost:%d" % port,
        }
        if port == 80:
            allowed.update({"127.0.0.1", "localhost"})
        return host in allowed

    def _origin_is_allowed(self) -> bool:
        origin = (self.headers.get("Origin") or "").strip().lower()
        if not origin:
            return True
        port = self.editor_server.server_address[1]
        return origin in {
            "http://127.0.0.1:%d" % port,
            "http://localhost:%d" % port,
        }

    def _unexpected_error(self) -> None:
        traceback.print_exc()
        self._send_error_json(500, "工具内部发生错误，本次操作未完成。请查看启动工具的终端。", "internal_error")

    def do_HEAD(self) -> None:
        self._handle_get()

    def do_GET(self) -> None:
        self._handle_get()

    def _handle_get(self) -> None:
        if not self._host_is_allowed():
            self._send_error_json(403, "请通过本机地址访问这个工具。", "forbidden")
            return
        path = urlsplit(self.path).path
        try:
            if path in STATIC_FILES:
                filename, content_type, inject_token = STATIC_FILES[path]
                file_path = WEB_DIR / filename
                data = file_path.read_bytes()
                if inject_token:
                    html = data.decode("utf-8").replace("__EDITOR_TOKEN__", self.editor_server.token)
                    data = html.encode("utf-8")
                self._send_bytes(200, data, content_type)
                return
            if path == "/api/health":
                self._send_json(200, {"app": APP_ID, "version": VERSION})
                return
            if path == "/api/entries":
                workspace = load_workspace(self.editor_server.mod_root)
                workspace["version"] = VERSION
                self._send_json(200, workspace)
                return
            self._send_error_json(404, "找不到这个页面。", "not_found")
        except Exception:
            self._unexpected_error()

    def do_PUT(self) -> None:
        if not self._host_is_allowed():
            self._send_error_json(403, "请通过本机地址访问这个工具。", "forbidden")
            return
        if urlsplit(self.path).path != "/api/entry":
            self._send_error_json(404, "找不到这个接口。", "not_found")
            return
        supplied = self.headers.get("X-Editor-Token") or ""
        if not hmac.compare_digest(supplied, self.editor_server.token):
            self._send_error_json(403, "页面会话已失效，请刷新页面后再保存。", "forbidden")
            return
        if not self._origin_is_allowed():
            self._send_error_json(403, "不允许从这个来源提交修改。", "forbidden")
            return
        content_type = (self.headers.get("Content-Type") or "").split(";", 1)[0].strip().lower()
        if content_type != "application/json":
            self._send_error_json(415, "保存请求必须是 JSON 格式。", "unsupported_media_type")
            return
        raw_length = self.headers.get("Content-Length")
        try:
            length = int(raw_length or "")
        except ValueError:
            self._send_error_json(400, "保存请求缺少有效的长度信息。", "bad_request")
            return
        if length < 0 or length > MAX_BODY_BYTES:
            self._send_error_json(413, "保存请求太大，无法处理。", "payload_too_large")
            return
        try:
            body_bytes = self.rfile.read(length)
            payload = json.loads(body_bytes.decode("utf-8"))
            if not isinstance(payload, dict):
                raise ValueError("JSON root is not an object")
        except (UnicodeDecodeError, ValueError):
            self._send_error_json(400, "保存请求不是有效的 JSON。", "bad_request")
            return

        try:
            result = save_entry(
                root=self.editor_server.mod_root,
                file=payload.get("file"),
                entry_id=payload.get("id"),
                new_text=payload.get("text"),
                expected_file_hash=payload.get("expectedFileHash"),
                expected_text=payload.get("expectedText"),
                backup_root=self.editor_server.backup_root,
            )
            self._send_json(200, result)
        except EditorError as exc:
            self._send_error_json(exc.status_code, exc.message, exc.code)
        except Exception:
            self._unexpected_error()


def _existing_editor_on_port(port: int) -> bool:
    connection = http.client.HTTPConnection("127.0.0.1", port, timeout=0.35)
    try:
        connection.request("GET", "/api/health")
        response = connection.getresponse()
        data = json.loads(response.read().decode("utf-8"))
        return response.status == 200 and data.get("app") == APP_ID
    except (OSError, ValueError, http.client.HTTPException):
        return False
    finally:
        connection.close()


def _open_browser(url: str) -> None:
    try:
        webbrowser.open(url, new=2)
    except Exception:
        pass


def main(argv: Optional[list] = None) -> int:
    parser = argparse.ArgumentParser(
        description="DMS2 Mod 文字查看与修改：本机浏览器小工具"
    )
    parser.add_argument(
        "--mod-root",
        type=Path,
        default=TOOL_DIR.parents[1],
        help="Mod 根目录（默认自动使用包含这个工具的 Mod）",
    )
    parser.add_argument(
        "--port",
        type=int,
        default=None,
        help="指定端口（默认从 8765 开始寻找空闲端口）",
    )
    parser.add_argument(
        "--backup-dir",
        type=Path,
        default=DEFAULT_BACKUP_DIR,
        help="保存前自动备份的位置",
    )
    parser.add_argument("--no-open", action="store_true", help="启动后不自动打开浏览器")
    args = parser.parse_args(argv)

    root = args.mod_root.expanduser().resolve()
    if not root.is_dir():
        print("找不到 Mod 目录：%s" % root, file=sys.stderr)
        return 1
    if args.port is not None and not 0 <= args.port <= 65535:
        print("端口必须在 0 到 65535 之间。", file=sys.stderr)
        return 1

    candidates = [args.port] if args.port is not None else list(PREFERRED_PORTS)
    server: Optional[EditorHTTPServer] = None
    for port in candidates:
        if args.port is None and _existing_editor_on_port(port):
            url = "http://127.0.0.1:%d/" % port
            print("文字工具已经在运行，直接打开现有页面：%s" % url)
            if not args.no_open:
                _open_browser(url)
            return 0
        try:
            server = EditorHTTPServer(
                ("127.0.0.1", port),
                root,
                backup_root=args.backup_dir,
            )
            break
        except OSError as exc:
            if args.port is not None or exc.errno not in (errno.EADDRINUSE, errno.EACCES):
                raise

    if server is None:
        print("没有找到可用端口。请关闭占用 8765-8784 的程序后重试。", file=sys.stderr)
        return 1

    actual_port = server.server_address[1]
    url = "http://127.0.0.1:%d/" % actual_port
    print("")
    print("  DMS2 文字工坊 已启动")
    print("  地址：%s" % url)
    print("  Mod ：%s" % root)
    print("  修改会直接保存到 Mod 文件，并自动备份原文件。")
    print("  使用期间请保持这个终端窗口开启；按 Ctrl+C 可关闭工具。")
    print("")
    sys.stdout.flush()

    if not args.no_open:
        timer = threading.Timer(0.2, _open_browser, args=(url,))
        timer.daemon = True
        timer.start()
    try:
        server.serve_forever(poll_interval=0.2)
    except KeyboardInterrupt:
        print("\n文字工具已关闭，已保存的修改仍然保留。")
    finally:
        server.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
