#!/usr/bin/env python3
"""XECTool 登录服务端参考实现（仅用 Python 标准库）。

默认提供：
    GET  /api/v1/health
    POST /api/v1/auth/login
    POST /api/v1/auth/verify

生产环境请放在 HTTPS 反向代理（Caddy / Nginx）后面，仅监听 127.0.0.1。
"""
from __future__ import annotations

import argparse
import base64
import datetime as dt
import getpass
import hashlib
import hmac
import json
import os
import re
import secrets
import sqlite3
import ssl
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

DEFAULT_DB = os.environ.get("XECT_DB_PATH") or str(Path(__file__).resolve().parent / "xectool_users.db")
PBKDF2_ITERATIONS = 210_000
TOKEN_TTL_SECONDS = 12 * 3600
USERNAME_RE = re.compile(r"^[A-Za-z0-9_.@-]{2,64}$")

_attempts: dict[tuple[str, str], list[float]] = {}
_attempts_lock = threading.Lock()
RATE_WINDOW = 300.0
RATE_MAX = 20


def utcnow() -> dt.datetime:
    return dt.datetime.now(dt.timezone.utc)


def iso(t: dt.datetime) -> str:
    return t.astimezone(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def connect(db_path: str) -> sqlite3.Connection:
    path = Path(db_path)
    path.parent.mkdir(parents=True, exist_ok=True)
    con = sqlite3.connect(str(path), timeout=10)
    con.row_factory = sqlite3.Row
    con.execute("PRAGMA journal_mode=WAL")
    return con


def init_db(db_path: str) -> None:
    con = connect(db_path)
    try:
        con.executescript(
            """
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                display_name TEXT NOT NULL DEFAULT '',
                password_hash TEXT NOT NULL,
                salt TEXT NOT NULL,
                iterations INTEGER NOT NULL,
                disabled INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                last_login_at TEXT
            );
            CREATE TABLE IF NOT EXISTS login_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL,
                ip TEXT NOT NULL DEFAULT '',
                device_id TEXT NOT NULL DEFAULT '',
                ok INTEGER NOT NULL DEFAULT 0,
                reason TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_login_log_username ON login_log(username);
            """
        )
        con.commit()
    finally:
        con.close()


def load_secret(db_path: str) -> bytes:
    env = os.environ.get("XECT_SECRET", "").strip()
    if env:
        return env.encode("utf-8")
    secret_file = Path(db_path).with_suffix(".secret")
    if secret_file.exists():
        return secret_file.read_text(encoding="utf-8").strip().encode("utf-8")
    value = secrets.token_urlsafe(48)
    secret_file.write_text(value, encoding="utf-8")
    try:
        os.chmod(secret_file, 0o600)
    except OSError:
        pass
    return value.encode("utf-8")


def hash_password(password: str, salt: bytes | None = None) -> tuple[str, str, int]:
    if salt is None:
        salt = secrets.token_bytes(16)
    digest = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, PBKDF2_ITERATIONS)
    return digest.hex(), salt.hex(), PBKDF2_ITERATIONS


def verify_password(password: str, expected_hex: str, salt_hex: str, iterations: int) -> bool:
    try:
        salt = bytes.fromhex(salt_hex)
        expected = bytes.fromhex(expected_hex)
    except ValueError:
        return False
    actual = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, iterations)
    return hmac.compare_digest(actual, expected)


def b64url(raw: bytes) -> str:
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode("ascii")


def b64url_decode(text: str) -> bytes:
    pad = "=" * (-len(text) % 4)
    return base64.urlsafe_b64decode(text + pad)


def issue_token(username: str, secret: bytes) -> tuple[str, int]:
    now = int(time.time())
    payload = {"sub": username, "iat": now, "exp": now + TOKEN_TTL_SECONDS, "iss": "xectool-auth"}
    body = b64url(json.dumps(payload, separators=(",", ":"), ensure_ascii=False).encode("utf-8"))
    sig = b64url(hmac.new(secret, body.encode("ascii"), hashlib.sha256).digest())
    return f"{body}.{sig}", now + TOKEN_TTL_SECONDS


def verify_token(token: str, secret: bytes) -> dict | None:
    try:
        body, sig = token.split(".", 1)
        expected = b64url(hmac.new(secret, body.encode("ascii"), hashlib.sha256).digest())
        if not hmac.compare_digest(sig, expected):
            return None
        payload = json.loads(b64url_decode(body).decode("utf-8"))
        if int(payload.get("exp", 0)) < int(time.time()):
            return None
        if payload.get("iss") != "xectool-auth" or not payload.get("sub"):
            return None
        return payload
    except Exception:
        return None


def rate_limit_check(ip: str, username: str) -> bool:
    """Return True if allowed, False if over the limit."""
    now = time.time()
    key = (ip, username.lower())
    with _attempts_lock:
        queue = [t for t in _attempts.get(key, []) if now - t < RATE_WINDOW]
        if len(queue) >= RATE_MAX:
            _attempts[key] = queue
            return False
        queue.append(now)
        _attempts[key] = queue
    return True


def rate_limit_clear(ip: str, username: str) -> None:
    with _attempts_lock:
        _attempts.pop((ip, username.lower()), None)


class AuthHandler(BaseHTTPRequestHandler):
    server_version = "XECToolAuth/1.0"
    protocol_version = "HTTP/1.1"

    @property
    def db_path(self) -> str:
        return self.server.db_path  # type: ignore[attr-defined]

    @property
    def secret(self) -> bytes:
        return self.server.secret  # type: ignore[attr-defined]

    def log_message(self, fmt: str, *args) -> None:
        sys.stderr.write("[%s] %s - %s\n" % (self.log_date_time_string(), self.address_string(), fmt % args))

    def _send(self, status: int, obj: dict) -> None:
        body = json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError):
            pass

    def _read_json(self) -> dict | None:
        try:
            length = int(self.headers.get("Content-Length", "0") or "0")
        except ValueError:
            return None
        if length <= 0 or length > 16384:
            return None
        raw = self.rfile.read(length)
        try:
            data = json.loads(raw.decode("utf-8"))
        except Exception:
            return None
        return data if isinstance(data, dict) else None

    def do_GET(self) -> None:  # noqa: N802
        path = self.path.split("?", 1)[0]
        if path == "/api/v1/health":
            self._send(200, {"ok": True, "service": "XECTool Auth", "time": iso(utcnow())})
        else:
            self._send(404, {"ok": False, "code": "not_found", "message": "接口不存在"})

    def do_POST(self) -> None:  # noqa: N802
        path = self.path.split("?", 1)[0]
        if path == "/api/v1/auth/login":
            self._login()
        elif path == "/api/v1/auth/verify":
            self._verify()
        else:
            # 未读取请求体时不能复用 HTTP/1.1 连接，否则残余 body 会被当成
            # 下一个请求行（表现为 501 Unsupported method）。
            self.close_connection = True
            self._send(404, {"ok": False, "code": "not_found", "message": "接口不存在"})

    def _log_login(self, username: str, device_id: str, ok: bool, reason: str) -> None:
        try:
            con = connect(self.db_path)
            try:
                con.execute(
                    "INSERT INTO login_log(username, ip, device_id, ok, reason, created_at) VALUES(?,?,?,?,?,?)",
                    (username[:64], self.client_address[0], device_id[:128], 1 if ok else 0, reason[:64], iso(utcnow())),
                )
                con.commit()
            finally:
                con.close()
        except Exception as exc:  # logging must never break login
            sys.stderr.write("login_log error: %s\n" % exc)

    def _login(self) -> None:
        data = self._read_json()
        if data is None:
            self._send(400, {"ok": False, "code": "bad_request", "message": "请求格式错误"})
            return
        username = str(data.get("username", "")).strip()
        password = str(data.get("password", ""))
        device_id = str(data.get("deviceId", ""))[:128]
        ip = self.client_address[0]
        if not username or not password:
            self._send(400, {"ok": False, "code": "missing_credentials", "message": "请输入账号和密码"})
            return
        if len(username) > 64 or len(password) > 256:
            self._send(400, {"ok": False, "code": "bad_request", "message": "账号或密码格式不正确"})
            return
        if not rate_limit_check(ip, username):
            self._log_login(username, device_id, False, "rate_limited")
            self._send(429, {"ok": False, "code": "too_many_attempts", "message": "尝试次数过多，请稍后再试"})
            return

        con = connect(self.db_path)
        try:
            user = con.execute("SELECT * FROM users WHERE username=?", (username,)).fetchone()
            valid = bool(user) and verify_password(password, user["password_hash"], user["salt"], user["iterations"])
            if not valid:
                self._log_login(username, device_id, False, "invalid_credentials")
                self._send(401, {"ok": False, "code": "invalid_credentials", "message": "账号或密码错误"})
                return
            if int(user["disabled"]):
                self._log_login(username, device_id, False, "disabled")
                self._send(403, {"ok": False, "code": "account_disabled", "message": "账号已被禁用，请联系管理员"})
                return
            rate_limit_clear(ip, username)
            now = utcnow()
            con.execute("UPDATE users SET last_login_at=? WHERE id=?", (iso(now), user["id"]))
            con.commit()
            token, exp = issue_token(user["username"], self.secret)
            self._log_login(user["username"], device_id, True, "ok")
            self._send(
                200,
                {
                    "ok": True,
                    "token": token,
                    "tokenType": "Bearer",
                    "expiresAt": iso(dt.datetime.fromtimestamp(exp, dt.timezone.utc)),
                    "user": {
                        "id": user["id"],
                        "username": user["username"],
                        "displayName": user["display_name"] or user["username"],
                    },
                },
            )
        finally:
            con.close()

    def _verify(self) -> None:
        token = ""
        auth = self.headers.get("Authorization", "")
        if auth.lower().startswith("bearer "):
            token = auth[7:].strip()
        if not token:
            data = self._read_json() or {}
            token = str(data.get("token", "")).strip()
        payload = verify_token(token, self.secret) if token else None
        if payload is None:
            self._send(401, {"ok": False, "code": "invalid_token", "message": "登录状态无效或已过期"})
            return
        con = connect(self.db_path)
        try:
            user = con.execute("SELECT * FROM users WHERE username=?", (payload["sub"],)).fetchone()
            if not user or int(user["disabled"]):
                self._send(401, {"ok": False, "code": "invalid_token", "message": "账号不可用"})
                return
            self._send(
                200,
                {
                    "ok": True,
                    "user": {"id": user["id"], "username": user["username"], "displayName": user["display_name"] or user["username"]},
                    "expiresAt": iso(dt.datetime.fromtimestamp(int(payload["exp"]), dt.timezone.utc)),
                },
            )
        finally:
            con.close()


def serve(args: argparse.Namespace) -> int:
    init_db(args.db)
    secret = load_secret(args.db)
    httpd = ThreadingHTTPServer((args.host, args.port), AuthHandler)
    httpd.db_path = args.db  # type: ignore[attr-defined]
    httpd.secret = secret  # type: ignore[attr-defined]
    if args.tls_cert and args.tls_key:
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.minimum_version = ssl.TLSVersion.TLSv1_2
        ctx.load_cert_chain(args.tls_cert, args.tls_key)
        httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
        scheme = "https"
    else:
        scheme = "http"
    print(f"XECTool Auth listening on {scheme}://{args.host}:{args.port} (db: {args.db})", flush=True)
    if scheme == "http":
        print("提示：生产环境请通过 HTTPS 反向代理暴露本服务。", flush=True)
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        print("stopping...", flush=True)
    finally:
        httpd.server_close()
    return 0


def open_for_admin(db_path: str) -> sqlite3.Connection:
    init_db(db_path)
    return connect(db_path)


def cmd_useradd(args: argparse.Namespace) -> int:
    username = args.username.strip()
    if not USERNAME_RE.match(username):
        print("用户名需为 2-64 位字母、数字或 _ . @ -", file=sys.stderr)
        return 2
    password = args.password
    if not password:
        password = getpass.getpass("密码: ")
        if password != getpass.getpass("再次输入密码: "):
            print("两次密码不一致", file=sys.stderr)
            return 2
    if len(password) < 8:
        print("密码至少 8 位", file=sys.stderr)
        return 2
    digest, salt, iterations = hash_password(password)
    con = open_for_admin(args.db)
    try:
        con.execute(
            "INSERT INTO users(username, display_name, password_hash, salt, iterations, disabled, created_at) VALUES(?,?,?,?,?,0,?)",
            (username, args.display_name or username, digest, salt, iterations, iso(utcnow())),
        )
        con.commit()
        print(f"已创建账号: {username}")
        return 0
    except sqlite3.IntegrityError:
        print(f"账号已存在: {username}", file=sys.stderr)
        return 3
    finally:
        con.close()


def cmd_userpasswd(args: argparse.Namespace) -> int:
    password = args.password or getpass.getpass("新密码: ")
    if len(password) < 8:
        print("密码至少 8 位", file=sys.stderr)
        return 2
    digest, salt, iterations = hash_password(password)
    con = open_for_admin(args.db)
    try:
        cur = con.execute(
            "UPDATE users SET password_hash=?, salt=?, iterations=? WHERE username=?",
            (digest, salt, iterations, args.username),
        )
        con.commit()
        if cur.rowcount == 0:
            print("账号不存在", file=sys.stderr)
            return 3
        print(f"已更新密码: {args.username}")
        return 0
    finally:
        con.close()


def cmd_userset(args: argparse.Namespace, disabled: int) -> int:
    con = open_for_admin(args.db)
    try:
        cur = con.execute("UPDATE users SET disabled=? WHERE username=?", (disabled, args.username))
        con.commit()
        if cur.rowcount == 0:
            print("账号不存在", file=sys.stderr)
            return 3
        print(("已禁用: " if disabled else "已启用: ") + args.username)
        return 0
    finally:
        con.close()


def cmd_userlist(args: argparse.Namespace) -> int:
    con = open_for_admin(args.db)
    try:
        rows = con.execute("SELECT username, display_name, disabled, created_at, last_login_at FROM users ORDER BY id").fetchall()
        if not rows:
            print("(暂无账号)")
            return 0
        for r in rows:
            state = "禁用" if r["disabled"] else "正常"
            print(f"{r['username']:<24} {r['display_name']:<20} {state:<4} 创建 {r['created_at']} 最近登录 {r['last_login_at'] or '-'}")
        return 0
    finally:
        con.close()


def build_parser() -> argparse.ArgumentParser:
    common = argparse.ArgumentParser(add_help=False)
    common.add_argument("--db", default=DEFAULT_DB, help="SQLite 数据库路径（默认同目录 xectool_users.db）")
    p = argparse.ArgumentParser(description="XECTool 登录服务端（std-lib 参考实现）")
    sub = p.add_subparsers(dest="command", required=True)

    ps = sub.add_parser("serve", parents=[common], help="启动登录 API 服务")
    ps.add_argument("--host", default="127.0.0.1")
    ps.add_argument("--port", type=int, default=8787)
    ps.add_argument("--tls-cert", default="")
    ps.add_argument("--tls-key", default="")
    ps.set_defaults(func=serve)

    pa = sub.add_parser("useradd", parents=[common], help="创建账号")
    pa.add_argument("username")
    pa.add_argument("--password", default="", help="不提供则交互输入")
    pa.add_argument("--display-name", default="")
    pa.set_defaults(func=cmd_useradd)

    pp = sub.add_parser("userpasswd", parents=[common], help="修改密码")
    pp.add_argument("username")
    pp.add_argument("--password", default="")
    pp.set_defaults(func=cmd_userpasswd)

    pd = sub.add_parser("userdisable", parents=[common], help="禁用账号")
    pd.add_argument("username")
    pd.set_defaults(func=lambda a: cmd_userset(a, 1))

    pe = sub.add_parser("userenable", parents=[common], help="启用账号")
    pe.add_argument("username")
    pe.set_defaults(func=lambda a: cmd_userset(a, 0))

    pl = sub.add_parser("userlist", parents=[common], help="列出账号")
    pl.set_defaults(func=cmd_userlist)
    return p


def main() -> int:
    args = build_parser().parse_args()
    try:
        return int(args.func(args))
    except KeyboardInterrupt:
        return 130


if __name__ == "__main__":
    raise SystemExit(main())
