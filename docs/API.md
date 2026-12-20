# XECTool 登录 API

XECTool 客户端每次启动都会弹出登录窗口，并向登录服务器发送 JSON 请求。只有服务器返回成功，才会释放并启动主程序。

- 默认后端：**XEC Hub** `http://42.193.123.248:8010`，登录接口 `POST /api/login`（与 XEC 管理器共用账号）
- 备用后端：独立参考服务端 [`server/xectool_server.py`](../server/xectool_server.py)，登录接口 `POST /api/v1/auth/login`
- 客户端顺序：先请求 `{Base URL}/api/login`；仅当返回 **HTTP 404** 时回退到 `{Base URL}/api/v1/auth/login`
- 字符集：UTF-8 JSON
- 默认 XEC Hub 目前只有 HTTP（:8010），客户端对内置的 `42.193.123.248:8010` 与本机回环地址允许 HTTP；其它自定义地址强制 HTTPS。**建议尽快给 XEC Hub 配置 HTTPS 反向代理。**
- 超时：连接 10 秒、请求总 20 秒
- 客户端不保存密码，不保存登录 token；仅保存服务器地址、账号名（可取消“记住账号”）和随机设备 ID

## 1. XEC Hub 登录（默认）

`POST http://42.193.123.248:8010/api/login`

### 请求

```json
{ "username": "你的 XEC Hub 账号", "password": "登录密码" }
```

客户端还会附带 `deviceId`、`client`、`version` 字段（XEC Hub 会忽略）。XEC Hub 注册接口为 `POST /api/register`，请求体 `{ "username": "...", "password": "..." }`（用户名 2–32 位、密码至少 6 位）。

### 成功响应（HTTP 200）

```json
{ "ok": true, "token": "会话 token", "username": "账号", "is_admin": false }
```

客户端只判断 `ok: true` 并以 `username` 作为显示名；`token` 仅保留在内存，不写盘。

### 失败响应（HTTP 200）

```json
{ "ok": false, "error": "用户名或密码错误" }
```

`error` 会原样展示给用户（例如“该账号已被停用”）。注意 XEC Hub 的业务失败常以 HTTP 200 + `ok:false` 返回。

## 2. 独立参考服务端登录（回退）

`POST /api/v1/auth/login`

### 请求头

```
Content-Type: application/json
Accept: application/json
User-Agent: XECTool/1.0.0
```

### 请求体

```json
{
  "username": "admin",
  "password": "用户输入的密码",
  "deviceId": "32位十六进制随机ID",
  "client": "XECTool",
  "version": "1.0.0"
}
```

| 字段 | 类型 | 说明 |
|---|---|---|
| username | string | 账号，最长 64 字符 |
| password | string | 密码，最长 256 字符 |
| deviceId | string | 客户端本机随机生成的稳定设备 ID（首次启动创建） |
| client | string | 固定 `XECTool` |
| version | string | 客户端版本，如 `1.0.0` |

### 成功响应（HTTP 200）

```json
{
  "ok": true,
  "token": "可选：服务端签发的登录令牌",
  "tokenType": "Bearer",
  "expiresAt": "2026-12-20T15:00:00Z",
  "user": {
    "id": 1,
    "username": "admin",
    "displayName": "管理员"
  }
}
```

客户端判定成功的条件：HTTP 2xx 且响应 JSON 中 `ok: true`（也兼容 `success: true`）。
`token` 和 `expiresAt` 目前仅作返回信息保存于客户端内存，不落盘；登录窗口标题/主界面不依赖后续 token 校验。后续如果需要加强服务端会话，可使用 `/api/v1/auth/verify`。

### 失败响应

HTTP 状态码非 2xx，或 `ok` 不为 true：

```json
{
  "ok": false,
  "code": "invalid_credentials",
  "message": "账号或密码错误"
}
```

客户端优先显示 `message`（也兼容 `error`/`msg`）；没有时按 HTTP 状态码给出默认提示。

| HTTP | code | 含义 |
|---|---|---|
| 400 | `bad_request` / `missing_credentials` | 请求格式错误或账号密码为空 |
| 401 | `invalid_credentials` | 账号或密码错误 |
| 403 | `account_disabled` | 账号被禁用 |
| 404 | `not_found` | 接口不存在（通常是服务器地址填错） |
| 429 | `too_many_attempts` | 尝试次数过多 |
| 5xx | `server_error` | 服务端错误 |

## 3. 健康检查

`GET /api/v1/health`

```json
{ "ok": true, "service": "XECTool Auth", "time": "2026-12-20T03:30:00Z" }
```

## 4. 校验令牌（可选）

`POST /api/v1/auth/verify`

令牌可放在 `Authorization: Bearer <token>` 头，或请求体 `{ "token": "..." }`。

成功：

```json
{ "ok": true, "user": { "id": 1, "username": "admin", "displayName": "管理员" }, "expiresAt": "2026-12-20T15:00:00Z" }
```

失败（HTTP 401）：`{ "ok": false, "code": "invalid_token", "message": "登录状态无效或已过期" }`

## 参考实现

`server/xectool_server.py` 实现以上全部接口（包括验证和限流），请求/响应字段与本文档一致。

## 部署 Checklist

- [ ] 服务端监听 `127.0.0.1:8787`（或内网地址），由 Caddy / Nginx 反向代理 HTTPS
- [ ] 证书有效；客户端不做证书例外
- [ ] 至少创建一个账号，并设置强密码（≥ 12 位）
- [ ] 对公网开放时启用服务端限流 / 反向代理限速
- [ ] 备份 `xectool_users.db` 和 `xectool_users.secret`
- [ ] 用真实客户端或 curl 验证错误密码返回 401、正确密码返回 200
