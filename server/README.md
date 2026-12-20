# XECTool 登录服务端部署

`xectool_server.py` 是 XECTool 登录 API 的参考实现，只用 Python 3.10+ 标准库（无需 pip 安装），数据存储为 SQLite。

- 接口协议：[`../docs/API.md`](../docs/API.md)
- 默认监听：`127.0.0.1:8787`
- 默认数据库：脚本同目录 `xectool_users.db`（可用 `--db` 或 `XECT_DB_PATH` 修改）
- 签名密钥：默认生成在数据库旁的 `*.secret`，也可用环境变量 `XECT_SECRET` 指定

> **生产环境必须通过 HTTPS 暴露**。客户端会拒绝非本机回环地址的 `http://`，避免密码明文传输。
> 推荐：Uvicorn/Caddy/Nginx 终止 TLS → 转发至本机 `127.0.0.1:8787`。不要直接把 8787 端口暴露到公网。

## 1. 安装与账号管理

需要 Python 3.10 及以上。

```bash
# 创建账号（不传 --password 时会交互输入两次；至少 8 位，建议 12 位以上）
python xectool_server.py useradd admin --display-name "管理员"

# 查看账号
python xectool_server.py userlist

# 改密码 / 禁用 / 启用
python xectool_server.py userpasswd admin
python xectool_server.py userdisable admin
python xectool_server.py userenable admin
```

所有命令都可加 `--db /var/lib/xectool/users.db` 指定数据库位置。所有用户共用同一个数据库。
如需让用户自行注册，请按业务需求另写注册接口；默认不开放注册（更安全）。

## 2. 直接启动（本机联调）

```bash
python xectool_server.py serve --host 127.0.0.1 --port 8787 --db ./xectool_users.db
```

登录窗口默认连接内置 XEC Hub，不显示服务器地址。要临时改用本参考服务端做联调，可启动 XECTool 时加参数或设置环境变量：

```powershell
XECTool.exe --server http://127.0.0.1:8787
# 或
$env:XECT_SERVER_URL = "http://127.0.0.1:8787"; .\XECTool.exe
```

（仅建议本机测试这样用；覆盖不会绕过账号密码登录。）

或者给服务端加自签/正式证书（客户端会校验证书，自签需导入系统受信任根）：

```bash
python xectool_server.py serve --host 0.0.0.0 --port 8787 --tls-cert cert.pem --tls-key key.pem
```

正式使用推荐反向代理。

## 3. 推荐部署：Caddy（自动 HTTPS）

`/etc/caddy/Caddyfile`：

```caddy
auth.example.com {
    reverse_proxy 127.0.0.1:8787
    encode gzip
}
```

systemd 服务 `/etc/systemd/system/xectool-auth.service`：

```ini
[Unit]
Description=XECTool Auth API
After=network.target

[Service]
Type=simple
User=xectool
Group=xectool
WorkingDirectory=/opt/xectool
ExecStart=/usr/bin/python3 /opt/xectool/xectool_server.py serve --host 127.0.0.1 --port 8787 --db /var/lib/xectool/users.db
Restart=on-failure
RestartSec=3
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ReadWritePaths=/var/lib/xectool

[Install]
WantedBy=multi-user.target
```

初始化目录与账号：

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin xectool
sudo install -d -o xectool -g xectool -m 750 /opt/xectool /var/lib/xectool
sudo install -o xectool -g xectool -m 640 xectool_server.py /opt/xectool/xectool_server.py
sudo -u xectool python3 /opt/xectool/xectool_server.py useradd admin \
  --display-name "管理员" --db /var/lib/xectool/users.db
sudo systemctl daemon-reload
sudo systemctl enable --now xectool-auth
```

然后让 Caddy 指向 `auth.example.com`。

## 4. Nginx 反向代理示例

```nginx
server {
    listen 443 ssl http2;
    server_name auth.example.com;

    ssl_certificate     /etc/letsencrypt/live/auth.example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/auth.example.com/privkey.pem;

    location / {
        proxy_pass http://127.0.0.1:8787;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto https;
        proxy_read_timeout 30s;
    }
}
```

## 5. 测试

```bash
# 健康检查
curl -s https://auth.example.com/api/v1/health

# 错误密码应返回 401，body 中 message 为“账号或密码错误”
curl -i -X POST https://auth.example.com/api/v1/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"admin","password":"wrong","deviceId":"test","client":"XECTool","version":"1.0.0"}'

# 正确密码应返回 200 + ok:true + user
curl -s -X POST https://auth.example.com/api/v1/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"admin","password":"你的密码","deviceId":"test","client":"XECTool","version":"1.0.0"}'
```

## 6. 数据与安全

- 密码使用 PBKDF2-HMAC-SHA256（210,000 次迭代 + 16 字节随机盐）存储，不保存明文。
- 登录尝试按 `IP + 用户名` 做内存限流（5 分钟 20 次），触发返回 HTTP 429。
- 登录成功/失败都会写入 `login_log` 表（来源 IP、deviceId、时间、结果），不记录密码。
- 数据库、`.secret` 文件请设置为仅服务账号可读；定期备份。
- `XECT_SECRET` 固定后令牌在重启后仍有效（默认 12 小时）；更换密钥会让全部 token 失效（客户端每次重新登录，不影响使用）。
- 服务端不做账号注册和找回密码，避免被滥用；通过 `useradd` / `userpasswd` 管理。
- 参考实现没有内建“登录失败锁定账号”或复杂的设备绑定策略；生产可按需自行扩展。
- 再次强调：**请使用 HTTPS**，不要把 8787 直接暴露公网。

## 7. 常见问题

| 现象 | 排查 |
|---|---|
| 客户端提示“无法连接登录服务器” | 域名解析、防火墙、反向代理、证书是否有效 |
| 404 | 检查服务器地址是否填了正确域名/路径；接口为 `/api/v1/auth/login` |
| 401 账号或密码错误 | 用 `userlist` 检查账号，用 `userpasswd` 重置密码 |
| 403 账号已被禁用 | `userenable <username>` |
| 429 | 等 5 分钟或重启服务（内存限流） |
| 客户端提示服务器必须 HTTPS | 正式地址必须 `https://`；本机测试只能 `http://127.0.0.1:8787` |
